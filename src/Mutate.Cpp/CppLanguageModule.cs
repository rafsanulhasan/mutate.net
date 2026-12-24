using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Cpp;

/// <summary>
/// The C and C++ language module: a CMake project whose tests run with CTest. It copies the project, writes every
/// mutant behind <c>mutate_net_is(id)</c> into the copy, links the switch into every target and builds it once with the
/// project's own compiler. Mutants that do not compile are left out and marked compile errors. The build folder is kept,
/// so a later run builds only what changed. The artifact is that folder.
/// </summary>
public sealed partial class CppLanguageModule(CppEngine engine) : ILanguageModule
{
    /// <summary>The file that marks a CMake project.</summary>
    public const string ProjectFileName = "CMakeLists.txt";

    private static readonly string[] s_extensions = [".c", ".cc", ".cpp", ".cxx", ".c++", ".h", ".hh", ".hpp", ".hxx", ".h++", ".inl", ".ipp", ".tpp"];

    private IReadOnlyList<MutatorDescriptor>? _mutators;

    /// <summary><c>c</c> when the last built project has only C files, else <c>cpp</c>.</summary>
    public string Language { get; private set; } = "cpp";

    /// <summary>The engine and CMake this module runs.</summary>
    public CppEngine Engine => engine;

    /// <summary>CMake variables to configure the project with (<c>-DName=Value</c>).</summary>
    public IReadOnlyDictionary<string, string> Variables { get; init; } = new Dictionary<string, string>();

    /// <summary>What <see cref="CppTestRunner"/> needs from the last build.</summary>
    public CppTestSetup? Tests { get; private set; }

    /// <inheritdoc />
    public IReadOnlyList<MutatorDescriptor> Mutators => _mutators ??= engine.Core.Mutators("cpp");

    /// <summary>True when <paramref name="projectPath"/> names a CMakeLists.txt.</summary>
    public static bool IsProject(string projectPath) =>
        string.Equals(Path.GetFileName(projectPath), ProjectFileName, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public async Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string manifest = Path.GetFullPath(IsProject(request.ProjectPath) ? request.ProjectPath : Path.Combine(request.ProjectPath, ProjectFileName));
        string root = Path.GetDirectoryName(manifest)!;
        string outputDirectory = Path.GetFullPath(request.OutputDirectory);
        string work = Path.Combine(outputDirectory, "cpp");
        string sandbox = Path.Combine(work, "src");
        string build = Path.Combine(work, "build");
        string cmake = Path.Combine(work, "cmake");
        var timings = new PhaseTimings();
        try
        {
            using (timings.Measure("copy"))
            {
                if (Directory.Exists(sandbox))
                {
                    Directory.Delete(sandbox, recursive: true);
                }

                TreeBuild.Copy(root, sandbox, outputDirectory, BuildFolders(root));
                await TreeResources.WriteAsync(typeof(CppLanguageModule).Assembly, ["mutate_net.cmake", "mutate_net_switch.inc"], cmake, cancellationToken).ConfigureAwait(false);
            }

            string[] code = [.. Directory.EnumerateFiles(sandbox, "*", SearchOption.AllDirectories).Where(IsCode)];
            Language = code.Any(f => Path.GetExtension(f) is not (".c" or ".h")) ? "cpp" : "c";

            using (timings.Measure("configure"))
            {
                await ConfigureAsync(sandbox, build, cmake, cancellationToken).ConfigureAwait(false);
            }

            string before = Path.Combine(work, "instrumented.txt");
            TreeOutput output = await TreeBuild.RunAsync(
                engine.Core,
                new TreeInstrumentation(Language, root, sandbox, [], request.Filter),
                async (placed, token) =>
                {
                    await RenewAsync(before, sandbox, placed.Placed.Keys, token).ConfigureAwait(false);
                    return await CompileAsync(sandbox, build, token).ConfigureAwait(false);
                },
                timings,
                cancellationToken).ConfigureAwait(false);
            if (output.Errors.Count > 0)
            {
                return TreeBuild.Failed(Language, manifest, timings, output.Errors);
            }

            IReadOnlyList<CTest> tests = await ListTestsAsync(build, cancellationToken).ConfigureAwait(false);
            Tests = new CppTestSetup(tests, output.Mutants.Count, await FingerprintAsync(sandbox, code, output.Placed.Keys, cancellationToken).ConfigureAwait(false));
            return new MutationBuildResult
            {
                ProjectName = await NameAsync(build, cancellationToken).ConfigureAwait(false) ?? Path.GetFileName(root),
                ProjectPath = manifest,
                Language = Language,
                Mutants = output.Mutants,
                Warnings = output.Warnings,
                ArtifactPath = build,
                Timings = timings,
            };
        }
        catch (InvalidOperationException ex)
        {
            return TreeBuild.Failed(Language, manifest, timings, [ex.Message]);
        }
    }

    private static bool IsCode(string path) => s_extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>The folders the project was built in: they are not copied.</summary>
    private static HashSet<string> BuildFolders(string root) =>
        [.. Directory.EnumerateDirectories(root).Where(d => File.Exists(Path.Combine(d, "CMakeCache.txt"))).Select(d => Path.GetFileName(d))];

    private async Task ConfigureAsync(string sandbox, string build, string cmake, CancellationToken cancellationToken)
    {
        bool built = File.Exists(Path.Combine(build, "CMakeCache.txt"));
        ProcessResult result = await RunAsync().ConfigureAwait(false);
        if (result.ExitCode != 0 && built)
        {
            // The folder of an earlier run can be for another compiler or generator.
            Directory.Delete(build, recursive: true);
            result = await RunAsync().ConfigureAwait(false);
        }

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"CMake could not configure the project:{Environment.NewLine}{TreeBuild.Tail(result.Output + result.Error)}");
        }

        Task<ProcessResult> RunAsync() => ProcessRunner.RunAsync(
            engine.CMakePath,
            [
                "-S", sandbox,
                "-B", build,
                .. engine.Variable("CMAKE_GENERATOR") is null && ToolPath.Find("ninja", null, engine.Variable) is not null ? (string[])["-G", "Ninja"] : [],
                // Assertions stay on: many tests are made of them.
                "-DCMAKE_BUILD_TYPE=Debug",
                $"-DCMAKE_PROJECT_INCLUDE={Path.Combine(cmake, "mutate_net.cmake").Replace('\\', '/')}",
                .. Variables.Select(v => $"-D{v.Key}={v.Value}"),
            ],
            sandbox,
            null,
            null,
            cancellationToken);
    }

    /// <summary>
    /// Files that held mutants in an earlier build and are the project's own again get a new time: their copies are as
    /// old as the originals, so the build would keep the objects with the mutants.
    /// </summary>
    private static async Task RenewAsync(string list, string sandbox, IEnumerable<string> now, CancellationToken cancellationToken)
    {
        string[] current = [.. now];
        if (File.Exists(list))
        {
            foreach (string file in (await File.ReadAllLinesAsync(list, cancellationToken).ConfigureAwait(false)).Except(current, StringComparer.Ordinal).Select(f => Path.Combine(sandbox, f)).Where(File.Exists))
            {
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
            }
        }

        await File.WriteAllLinesAsync(list, current, cancellationToken).ConfigureAwait(false);
    }

    private async Task<CompileOutcome> CompileAsync(string sandbox, string build, CancellationToken cancellationToken)
    {
        // Go on after an error, to find all mutants that do not compile in one build.
        string[] keepGoing = File.Exists(Path.Combine(build, "build.ninja")) ? ["--", "-k", "0"] : File.Exists(Path.Combine(build, "Makefile")) ? ["--", "-k"] : [];
        ProcessResult result = await ProcessRunner.RunAsync(
            engine.CMakePath,
            ["--build", build, "--config", "Debug", "--parallel", Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture), .. keepGoing],
            build,
            new Dictionary<string, string?> { ["LC_ALL"] = "C", ["VSLANG"] = "1033" },
            null,
            cancellationToken).ConfigureAwait(false);
        string output = result.Output + result.Error;
        return result.ExitCode == 0 ? CompileOutcome.Success : new CompileOutcome(false, ReadErrors(output, sandbox), output);
    }

    /// <summary>
    /// The errors of GCC, Clang or MSVC in the project's files. An error inside a library's template is at the places
    /// that use it, which the compiler names in notes.
    /// </summary>
    internal static IReadOnlyList<SourceError> ReadErrors(string output, string sandbox)
    {
        var errors = new List<SourceError>();
        var uses = new List<SourceError>();
        foreach (Match match in Position().Matches(output))
        {
            string file = Path.GetRelativePath(sandbox, match.Groups["file"].Value.Trim()).Replace('\\', '/');
            if (file.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(file))
            {
                continue;
            }

            string text = match.Groups["text"].Value.Trim();
            int column = match.Groups["column"].Success ? int.Parse(match.Groups["column"].Value, CultureInfo.InvariantCulture) : 0;
            var error = new SourceError(file, int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture), column, ErrorWord().Replace(text, ""));
            (ErrorWord().IsMatch(text) ? errors : uses).Add(error);
        }

        return errors.Count > 0 ? errors : uses;
    }

    private async Task<IReadOnlyList<CTest>> ListTestsAsync(string build, CancellationToken cancellationToken)
    {
        ProcessResult result = await ProcessRunner.RunAsync(engine.CTestPath, ["--show-only=json-v1", "-C", "Debug"], build, null, null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"CTest could not list the tests: {TreeBuild.Tail(result.Error + result.Output)}");
        }

        IReadOnlyList<CTest> tests = CTest.Read(result.Output, build);
        return tests.Count > 0
            ? tests
            : throw new InvalidOperationException(
                "CTest finds no tests in this project. It needs enable_testing() in the top CMakeLists.txt and add_test, gtest_discover_tests or the like; a variable that turns the tests on can be given with --property Name=Value.");
    }

    /// <summary>A hash of all code without mutants, tests above all: verdicts are reused while it stays the same.</summary>
    private static async Task<string> FingerprintAsync(string sandbox, IEnumerable<string> code, IEnumerable<string> mutated, CancellationToken cancellationToken)
    {
        HashSet<string> left = [.. mutated.Select(f => Path.GetFullPath(Path.Combine(sandbox, f)))];
        var text = new StringBuilder();
        IEnumerable<string> lists = Directory.EnumerateFiles(sandbox, ProjectFileName, SearchOption.AllDirectories);
        foreach (string file in code.Concat(lists).Where(f => !left.Contains(f)).Order(StringComparer.Ordinal))
        {
            text.Append(Path.GetRelativePath(sandbox, file)).Append('\0')
                .Append((await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false)).ReplaceLineEndings("\n")).Append('\0');
        }

        return ResultCache.HashText(text.ToString());
    }

    private static async Task<string?> NameAsync(string build, CancellationToken cancellationToken)
    {
        const string Entry = "CMAKE_PROJECT_NAME:STATIC=";
        string[] cache = await File.ReadAllLinesAsync(Path.Combine(build, "CMakeCache.txt"), cancellationToken).ConfigureAwait(false);
        return cache.FirstOrDefault(l => l.StartsWith(Entry, StringComparison.Ordinal))?[Entry.Length..] is { Length: > 0 } name ? name : null;
    }

    // GCC and Clang: file:line:column: error: text. MSVC: file(line,column): error C2065: text.
    [GeneratedRegex(@"^(?:In file included from )?\s*(?<file>(?:[A-Za-z]:)?[^:\r\n(]+)(?::(?<line>\d+)(?::(?<column>\d+))?|\((?<line>\d+)(?:,(?<column>\d+))?\))\s?:\s+(?<text>(?:(?:fatal )?error|note|required).*)$", RegexOptions.Multiline)]
    private static partial Regex Position();

    [GeneratedRegex(@"^(?:fatal )?error(?: \w+)?:\s*")]
    private static partial Regex ErrorWord();
}

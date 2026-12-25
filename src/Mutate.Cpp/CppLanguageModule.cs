using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MutateNet.Asm;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Cpp;

/// <summary>
/// The C and C++ language module: a CMake project whose tests run with CTest. It copies the project, writes every
/// mutant behind <c>mutate_net_is(id)</c> into the copy, links the switch into every target and builds it once with the
/// project's own compiler. Mutants that do not compile are left out and marked compile errors. The build folder is kept,
/// so a later run builds only what changed. The artifact is that folder. Assembly files of the project are mutated too.
/// </summary>
public sealed partial class CppLanguageModule(CppEngine engine) : ILanguageModule
{
    /// <summary>The file that marks a CMake project.</summary>
    public const string ProjectFileName = "CMakeLists.txt";

    private static readonly string[] s_extensions = [".c", ".cc", ".cpp", ".cxx", ".c++", ".h", ".hh", ".hpp", ".hxx", ".h++", ".inl", ".ipp", ".tpp"];

    private readonly TaskCompletionSource _configured = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IReadOnlyList<MutatorDescriptor>? _mutators;

    /// <summary><c>c</c> when the last built project has only C files, <c>assembly</c> when all its mutants are in assembly files, else <c>cpp</c>.</summary>
    public string Language { get; private set; } = "cpp";

    /// <summary>Completes when CMake has configured the project, with everything it fetches.</summary>
    public Task Configured => _configured.Task;

    /// <summary><c>c</c> or <c>cpp</c>: the language of the code besides assembly.</summary>
    internal string CodeLanguage { get; private set; } = "cpp";

    /// <summary>The engine and CMake this module runs.</summary>
    public CppEngine Engine => engine;

    /// <summary>CMake variables to configure the project with (<c>-DName=Value</c>).</summary>
    public IReadOnlyDictionary<string, string> Variables { get; init; } = new Dictionary<string, string>();

    /// <summary>What <see cref="CppTestRunner"/> needs from the last build.</summary>
    public CppTestSetup? Tests { get; private set; }

    /// <inheritdoc />
    public IReadOnlyList<MutatorDescriptor> Mutators => _mutators ??= [.. engine.Core.Mutators("cpp"), .. AssemblyMutators.All];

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
            Language = code.Any(f => Path.GetExtension(f) is not (".c" or ".h") && !AssemblyInstrumenter.IsCode(f)) ? "cpp" : "c";
            CodeLanguage = Language;

            using (timings.Measure("configure"))
            {
                await ConfigureAsync(sandbox, build, Path.Combine(cmake, "mutate_net.cmake"), [], cancellationToken).ConfigureAwait(false);
            }

            _configured.TrySetResult();

            string before = Path.Combine(work, "instrumented.txt");
            var assembly = new AssemblyInstrumentation(root, sandbox, request.Filter, await ProcessorAsync(build, cancellationToken).ConfigureAwait(false), Format());
            int firstAssembly = 1;
            TreeOutput output = await TreeBuild.RunAsync(
                async (skip, token) =>
                {
                    TreeOutput code = await engine.Core.InstrumentAsync(new TreeInstrumentation(Language, root, sandbox, [], request.Filter), skip, token).ConfigureAwait(false);
                    firstAssembly = code.Mutants.Count + 1;
                    return Join(code, AssemblyInstrumenter.Instrument(assembly, firstAssembly, skip.ToHashSet()));
                },
                sandbox,
                async (placed, token) =>
                {
                    await RenewAsync(before, sandbox, placed.Placed.Keys, token).ConfigureAwait(false);
                    return await CompileAsync(sandbox, build, Environment.ProcessorCount, token).ConfigureAwait(false);
                },
                timings,
                cancellationToken).ConfigureAwait(false);
            if (output.Errors.Count > 0)
            {
                return TreeBuild.Failed(Language, manifest, timings, output.Errors);
            }

            ILookup<bool, Mutant> all = output.Mutants.ToLookup(m => m.Id >= firstAssembly);
            (IReadOnlyList<Mutant> assembled, IReadOnlyList<string> unused) = AssemblyInstrumenter.KeepAssembled([.. all[true]], build);
            Mutant[] mutants = [.. all[false], .. assembled];
            if (assembled.Count > 0 && assembled.Count == mutants.Length)
            {
                Language = "assembly";
            }

            IReadOnlyList<CTest> tests = await ListTestsAsync(build, cancellationToken).ConfigureAwait(false);
            Tests = new CppTestSetup(tests, mutants.Length == 0 ? 0 : mutants[^1].Id, await FingerprintAsync(sandbox, code, output.Placed.Keys, cancellationToken).ConfigureAwait(false));
            return new MutationBuildResult
            {
                ProjectName = await NameAsync(build, cancellationToken).ConfigureAwait(false) ?? Path.GetFileName(root),
                ProjectPath = manifest,
                Language = Language,
                Mutants = mutants,
                Warnings = [.. output.Warnings, .. Unused(unused)],
                ArtifactPath = build,
                Timings = timings,
            };
        }
        catch (InvalidOperationException ex)
        {
            return TreeBuild.Failed(Language, manifest, timings, [ex.Message]);
        }
    }

    // A project may hold the assembly of many processors, so all of it goes in one line.
    private static string[] Unused(IReadOnlyList<string> files) => files.Count == 0
        ? []
        : [$"Not mutated, because the build does not use {(files.Count == 1 ? "it" : "them")}: {string.Join(", ", files)}"];

    private static bool IsCode(string path) => s_extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) || AssemblyInstrumenter.IsCode(path);

    private static TreeOutput Join(TreeOutput code, TreeOutput assembly) => new(
        [.. code.Mutants, .. assembly.Mutants],
        [.. code.Errors, .. assembly.Errors],
        [.. code.Warnings, .. assembly.Warnings],
        code.Placed.Concat(assembly.Placed).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));

    private static ObjectFormat Format() =>
        OperatingSystem.IsWindows() ? ObjectFormat.Coff : OperatingSystem.IsMacOS() ? ObjectFormat.MachO : ObjectFormat.Elf;

    /// <summary>The processor CMake builds for, which is another one than this machine's with a toolchain file.</summary>
    private static async Task<string> ProcessorAsync(string build, CancellationToken cancellationToken)
    {
        string folder = Path.Combine(build, "CMakeFiles");
        foreach (string file in Directory.EnumerateFiles(folder, "CMakeSystem.cmake", SearchOption.AllDirectories))
        {
            if (SystemProcessor().Match(await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false)) is { Success: true } found)
            {
                return found.Groups["name"].Value;
            }
        }

        return System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString();
    }

    [GeneratedRegex("""set\(CMAKE_SYSTEM_PROCESSOR "(?<name>[^"]+)"\)""")]
    private static partial Regex SystemProcessor();

    /// <summary>The folders the project was built in: they are not copied.</summary>
    internal static HashSet<string> BuildFolders(string root) =>
        [.. Directory.EnumerateDirectories(root).Where(d => File.Exists(Path.Combine(d, "CMakeCache.txt"))).Select(d => Path.GetFileName(d))];

    /// <summary>Configures a copy of the project.</summary>
    /// <param name="sandbox">The copy.</param>
    /// <param name="build">The build folder, kept between runs.</param>
    /// <param name="include">The CMake file to include after each <c>project()</c>.</param>
    /// <param name="more">More arguments for CMake.</param>
    /// <param name="cancellationToken">Stops CMake.</param>
    internal async Task ConfigureAsync(string sandbox, string build, string include, IReadOnlyList<string> more, CancellationToken cancellationToken)
    {
        // CMake remembers the variables of an earlier run, also those that are no longer given.
        string given = Path.Combine(build, "mutate-net-variables.txt");
        string variables = string.Concat(Variables.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{v.Key}={v.Value}\n"));
        if (File.Exists(Path.Combine(build, "CMakeCache.txt"))
            && (File.Exists(given) ? await File.ReadAllTextAsync(given, cancellationToken).ConfigureAwait(false) : "") != variables)
        {
            Directory.Delete(build, recursive: true);
        }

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

        await File.WriteAllTextAsync(given, variables, cancellationToken).ConfigureAwait(false);

        Task<ProcessResult> RunAsync() => ProcessRunner.RunAsync(
            engine.CMakePath,
            [
                "-S", sandbox,
                "-B", build,
                .. engine.Variable("CMAKE_GENERATOR") is null && ToolPath.Find("ninja", null, engine.Variable) is not null ? (string[])["-G", "Ninja"] : [],
                // Assertions stay on: many tests are made of them.
                "-DCMAKE_BUILD_TYPE=Debug",
                $"-DCMAKE_PROJECT_INCLUDE={include.Replace('\\', '/')}",
                .. more,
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

    /// <summary>Builds a configured copy.</summary>
    internal async Task<CompileOutcome> CompileAsync(string sandbox, string build, int parallel, CancellationToken cancellationToken)
    {
        // Go on after an error, to find all mutants that do not compile in one build.
        string[] keepGoing = File.Exists(Path.Combine(build, "build.ninja")) ? ["--", "-k", "0"] : File.Exists(Path.Combine(build, "Makefile")) ? ["--", "-k"] : [];
        ProcessResult result = await ProcessRunner.RunAsync(
            engine.CMakePath,
            ["--build", build, "--config", "Debug", "--parallel", parallel.ToString(CultureInfo.InvariantCulture), .. keepGoing],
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
            if (text.StartsWith("Info:", StringComparison.Ordinal))
            {
                // The GNU assembler gives the error's place in the macro, and after it the line that uses the macro.
                text = errors.Count > 0 ? errors[^1].Message : text;
                errors.Add(new SourceError(file, int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture), column, text));
                continue;
            }

            var error = new SourceError(file, int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture), column, ErrorWord().Replace(text, ""));
            (ErrorWord().IsMatch(text) ? errors : uses).Add(error);
        }

        return errors.Count > 0 ? errors : uses;
    }

    /// <summary>The tests of a build.</summary>
    internal async Task<IReadOnlyList<CTest>> ListTestsAsync(string build, CancellationToken cancellationToken)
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

    // GCC and Clang: file:line:column: error: text. The GNU assembler: file:line: Error: text. MSVC: file(line,column): error C2065: text.
    [GeneratedRegex(@"^(?:In file included from )?\s*(?<file>(?:[A-Za-z]:)?[^:\r\n(]+)(?::(?<line>\d+)(?::(?<column>\d+))?|\((?<line>\d+)(?:,(?<column>\d+))?\))\s?:\s+(?<text>(?:(?:fatal )?[Ee]rror|note|required|Info: macro invoked).*)$", RegexOptions.Multiline)]
    private static partial Regex Position();

    [GeneratedRegex(@"^(?:fatal )?[Ee]rror(?: \w+)?:\s*")]
    private static partial Regex ErrorWord();
}

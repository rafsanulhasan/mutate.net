using System.Globalization;
using System.Text.RegularExpressions;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Cpp;

/// <summary>
/// Measures the code coverage of a C or C++ project with the compiler's own counters and tools: GCC with gcov, Clang with
/// llvm-cov. It takes a second build, of a copy without mutants, and one run of its tests. The build folder is kept, so a
/// later run builds only what changed. Visual C++ has no such counters.
/// </summary>
public static partial class CppCodeCoverage
{
    private const string Include = "mutate_net_coverage.cmake";

    /// <summary>Why there are no figures with MSVC.</summary>
    internal const string NoCounters = "The Visual C++ compiler has no coverage counters; these figures need GCC or Clang.";

    /// <summary>Why there are no figures for assembly.</summary>
    internal const string Assembly = "Coverage is not measured for assembly: compilers count only C and C++ code.";

    /// <summary>Builds the project with counters, runs its tests and reads what they covered.</summary>
    /// <param name="module">The module that built the project with its mutants.</param>
    /// <param name="project">The CMakeLists.txt, or its folder.</param>
    /// <param name="filter">The files to report.</param>
    /// <param name="testFilter">The tests to run; null for all.</param>
    /// <param name="output">The run's output folder.</param>
    /// <param name="cancellationToken">Stops the build and the tests.</param>
    public static async Task<CodeCoverage> MeasureAsync(
        CppLanguageModule module, string project, MutationFilter filter, TestFilter? testFilter, string output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(filter);
        await OffContext.Leave();
        string root = Path.GetFullPath(CppLanguageModule.IsProject(project) ? Path.GetDirectoryName(Path.GetFullPath(project))! : project);
        output = Path.GetFullPath(output);
        HashSet<string> files = [.. await module.Engine.Core.FilesAsync(module.CodeLanguage, root, [], filter, cancellationToken)];
        if (files.Count == 0)
        {
            return CodeCoverage.NotMeasured(Assembly);
        }

        string work = Path.Combine(output, "cpp", "code-coverage");
        string sandbox = Path.Combine(work, "src");
        string build = Path.Combine(work, "build");
        if (Directory.Exists(sandbox))
        {
            Directory.Delete(sandbox, recursive: true);
        }

        TreeBuild.Copy(root, sandbox, output, CppLanguageModule.BuildFolders(root));
        await TreeResources.WriteAsync(typeof(CppCodeCoverage).Assembly, [Include], work, cancellationToken);
        await module.ConfigureAsync(sandbox, build, Path.Combine(work, Include), Fetched(Path.Combine(output, "cpp", "build", "_deps")), cancellationToken);
        string[] compiler = await File.ReadAllLinesAsync(Path.Combine(build, "mutate-net-compiler.txt"), cancellationToken);
        bool gcc = compiler[0] == "GNU";
        if (!gcc && (!compiler[0].Contains("Clang", StringComparison.Ordinal) || Path.GetFileNameWithoutExtension(compiler[1]).EndsWith("clang-cl", StringComparison.OrdinalIgnoreCase)))
        {
            return CodeCoverage.NotMeasured(compiler[0] == "MSVC" ? NoCounters : $"Coverage is measured with GCC and Clang, and this project is built with {Path.GetFileName(compiler[1])}.");
        }

        if (await ReaderAsync(gcc, compiler[1], work, cancellationToken) is not { } reader)
        {
            return CodeCoverage.NotMeasured($"The {(gcc ? "gcov" : "llvm-cov")} that belongs to {compiler[1]} was not found.");
        }

        CompileOutcome compiled = await module.CompileAsync(sandbox, build, Platform.HalfTheCores(Environment.ProcessorCount), cancellationToken);
        if (!compiled.Succeeded)
        {
            throw new InvalidOperationException($"the build with coverage counters failed: {TreeBuild.Tail(compiled.Output)}");
        }

        // Counts of an earlier run would be added to.
        foreach (string old in Directory.EnumerateFiles(build, "*.gcda", SearchOption.AllDirectories))
        {
            File.Delete(old);
        }

        string counts = Path.Combine(work, "counts");
        if (Directory.Exists(counts))
        {
            Directory.Delete(counts, recursive: true);
        }

        Directory.CreateDirectory(counts);
        await using (var runner = new CppTestRunner(new CppTestRunnerOptions
        {
            Setup = new CppTestSetup(await module.ListTestsAsync(build, cancellationToken)),
            CoverageDirectory = work,
            TestFilter = testFilter,
            Concurrency = Platform.HalfTheCores(Environment.ProcessorCount),
            Environment = new Dictionary<string, string?> { ["LLVM_PROFILE_FILE"] = Path.Combine(counts, "%p-%m.profraw") },
        }))
        {
            await runner.RunOnceAsync(cancellationToken);
        }

        var coverage = new CodeCoverage();
        if (gcc)
        {
            // A command line has a limit.
            string[] notes = [.. Directory.EnumerateFiles(build, "*.gcno", SearchOption.AllDirectories)];
            ProcessResult[] read = await Task.WhenAll(notes.Chunk(Math.Clamp(notes.Length / Environment.ProcessorCount + 1, 1, 50)).Select(chunk =>
                ProcessRunner.RunAsync(reader, ["-b", "-c", "-t", .. chunk], build, new Dictionary<string, string?> { ["LC_ALL"] = "C" }, null, cancellationToken)));
            foreach (ProcessResult result in read)
            {
                if (result.ExitCode != 0)
                {
                    throw new InvalidOperationException($"gcov failed: {TreeBuild.Tail(result.Error)}");
                }

                ReadGcov(result.Output, build, sandbox, files, coverage);
            }

            return coverage;
        }

        string[] counted = [.. Directory.EnumerateFiles(counts)];
        if (counted.Length == 0)
        {
            return CodeCoverage.NotMeasured("No test wrote coverage counts.");
        }

        LlvmCoverage.Read(
            await LlvmCoverage.ExportAsync(Path.GetDirectoryName(reader)!, counted, Directory.EnumerateFiles(build, Everything, SearchOption.AllDirectories).Where(HasCounters), work, cancellationToken),
            path => Path.GetRelativePath(sandbox, path).Replace('\\', '/') is { } file && files.Contains(file) ? file : null,
            (_, _) => false,
            coverage);
        return coverage;
    }

    private const string Everything = "*";

    // Libraries that the project fetches have none.
    private static bool HasCounters(string path) => Path.GetExtension(path) is ".o" or ".obj" && File.ReadAllBytes(path).AsSpan().IndexOf("__llvm_cov"u8) >= 0;

    /// <summary>Uses the libraries that the first build fetched.</summary>
    private static string[] Fetched(string folder) => !Directory.Exists(folder)
        ? []
        : [.. Directory.EnumerateDirectories(folder, "*-src").Order(StringComparer.Ordinal).Select(d => $"-DFETCHCONTENT_SOURCE_DIR_{Path.GetFileName(d)[..^4].ToUpperInvariant()}={d.Replace('\\', '/')}")];

    /// <summary>The tool that reads the compiler's counters, or null.</summary>
    private static async Task<string?> ReaderAsync(bool gcc, string compiler, string work, CancellationToken cancellationToken)
    {
        if (!gcc)
        {
            return await AskAsync("-print-prog-name=llvm-cov") is { } cov && Path.IsPathRooted(cov) && File.Exists(cov) ? cov : null;
        }

        // gcov reads only the files of its own version: g++-13 has gcov-13 next to it.
        string? major = (await AskAsync("-dumpversion"))?.Split('.')[0];
        Match name = GccName().Match(Path.GetFileNameWithoutExtension(compiler) is { } plain && OperatingSystem.IsWindows() ? plain : Path.GetFileName(compiler));
        string prefix = name.Groups["prefix"].Value;
        string folder = Path.GetDirectoryName(compiler)!;
        return new[] { $"{prefix}gcov-{major}", $"{prefix}gcov", $"gcov-{major}", "gcov" }
            .Select(n => Path.Combine(folder, Platform.Executable(n, OperatingSystem.IsWindows())))
            .FirstOrDefault(File.Exists);

        async Task<string?> AskAsync(string question)
        {
            ProcessResult result = await ProcessRunner.RunAsync(compiler, [question], work, null, null, cancellationToken);
            return result.ExitCode == 0 ? result.Output.Trim() : null;
        }
    }

    /// <summary>
    /// Reads gcov's text. Code of a header is in it once for each file that includes it, and a template once for each set of
    /// types: a line, branch or function is covered when one of them ran.
    /// </summary>
    /// <param name="text">What <c>gcov -b -c -t</c> wrote.</param>
    /// <param name="build">The folder that relative paths start from.</param>
    /// <param name="sandbox">The folder of the project.</param>
    /// <param name="files">The files to report, relative to the project.</param>
    /// <param name="coverage">Where the figures go.</param>
    internal static void ReadGcov(string text, string build, string sandbox, IReadOnlySet<string> files, CodeCoverage coverage)
    {
        string? file = null;
        int number = 0;
        var functions = new List<(string Name, bool Ran)>();
        var branches = new List<(bool Taken, string Kind)>();
        foreach (string line in text.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (Function().Match(line) is { Success: true } function)
            {
                if (!function.Groups["name"].Value.StartsWith("_GLOBAL_", StringComparison.Ordinal) && !function.Groups["name"].Value.Contains("__static_initialization_and_destruction", StringComparison.Ordinal))
                {
                    functions.Add((function.Groups["name"].Value, function.Groups["count"].Value != "0"));
                }
            }
            else if (Branch().Match(line) is { Success: true } branch)
            {
                branches.Add((branch.Groups["count"].Success && branch.Groups["count"].Value != "0", branch.Groups["kind"].Value));
            }
            else if (Line().Match(line) is { Success: true } code)
            {
                Close();
                number = int.Parse(code.Groups["line"].Value, CultureInfo.InvariantCulture);
                if (number == 0)
                {
                    if (code.Groups["text"].Value.StartsWith("Source:", StringComparison.Ordinal))
                    {
                        string path = Path.GetRelativePath(sandbox, Path.GetFullPath(code.Groups["text"].Value["Source:".Length..], build)).Replace('\\', '/');
                        file = files.Contains(path) ? path : null;
                    }
                }
                else if (file is not null)
                {
                    string count = code.Groups["count"].Value;
                    // Before the brace that ends a block, exceptions destroy its variables; nobody wrote that.
                    bool cleanup = count == "=====" && code.Groups["text"].Value.Trim() == "}";
                    if (count != "-" && !cleanup)
                    {
                        // gcov writes ##### for a line that never ran.
                        coverage.AddLine(file, number, char.IsAsciiDigit(count[0]));
                    }

                    foreach ((string name, bool lambda, bool ran) in Told(functions, number))
                    {
                        coverage.AddMethod(file, name, ran);
                        if (lambda)
                        {
                            coverage.AddPart(file, name, number, ran);
                        }
                    }
                }

                functions.Clear();
            }
        }

        Close();

        // The branches of a line come after it.
        void Close()
        {
            if (file is not null && number > 0)
            {
                // A call that can throw has two ways on. That is no decision of the code.
                var decided = new List<bool>();
                for (int i = 0; i < branches.Count; i++)
                {
                    if (i + 1 < branches.Count && (branches[i].Kind == "throw" || branches[i + 1].Kind == "throw"))
                    {
                        i++;
                    }
                    else if (branches[i].Kind != "throw")
                    {
                        decided.Add(branches[i].Taken);
                    }
                }

                for (int i = 0; i < decided.Count; i++)
                {
                    coverage.AddBranch(file, i.ToString(CultureInfo.InvariantCulture), number, decided[i]);
                }
            }

            branches.Clear();
        }
    }

    /// <summary>
    /// Tells the functions of a line apart. The copies of a template are one function; so are those of a lambda in it, but two lambdas
    /// of the same function are two.
    /// </summary>
    private static IEnumerable<(string Name, bool Lambda, bool Ran)> Told(IEnumerable<(string Name, bool Ran)> functions, int line)
    {
        var within = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach ((string name, bool ran) in functions.OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            if (Lambda().Match(name) is not { Success: true } lambda)
            {
                yield return (line.ToString(CultureInfo.InvariantCulture), false, ran);
                continue;
            }

            string outer = lambda.Groups["outer"].Value;
            if (!within.TryGetValue(outer, out List<string>? known))
            {
                within[outer] = known = [];
            }

            if (!known.Contains(lambda.Groups["lambda"].Value))
            {
                known.Add(lambda.Groups["lambda"].Value);
            }

            yield return (string.Create(CultureInfo.InvariantCulture, $"{line}:{known.IndexOf(lambda.Groups["lambda"].Value)}"), true, ran);
        }
    }

    // _ZZ3runiENKUliE0_clEi is the second lambda with an int in run(int).
    [GeneratedRegex(@"^(?<outer>_ZZ.+?NK?)(?<lambda>Ul.+?E\d*_)cl")]
    private static partial Regex Lambda();

    [GeneratedRegex(@"^(?<prefix>.*-)?(?:gcc|g\+\+|cc|c\+\+)(?:-[\d.]+)?$")]
    private static partial Regex GccName();

    [GeneratedRegex(@"^function (?<name>.+) called (?<count>\d+) returned ")]
    private static partial Regex Function();

    [GeneratedRegex(@"^branch\s+\d+ (?:taken (?<count>\d+)|never executed)(?: \((?<kind>\w+)\))?")]
    private static partial Regex Branch();

    [GeneratedRegex(@"^\s*(?<count>-|#####|=====|\d+\*?):\s*(?<line>\d+):(?<text>.*)$")]
    private static partial Regex Line();
}

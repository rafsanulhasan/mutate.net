using System.Globalization;
using System.Text;
using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>What is sent to the model for one mutant.</summary>
/// <param name="System">The instructions.</param>
/// <param name="User">The mutant, its source and an example test file.</param>
internal sealed record TestSuggestionPrompt(string System, string User);

/// <summary>The model's answer for one mutant.</summary>
/// <param name="Row">The mutant.</param>
/// <param name="Verdict"><c>test</c> (a test was proposed), <c>equivalent</c> (the model thinks no test can tell), <c>error</c> or <c>dry-run</c>.</param>
/// <param name="Explanation">Why the test kills the mutant, why it is equivalent, or what went wrong.</param>
/// <param name="Code">The proposed test, when there is one.</param>
/// <param name="TestFile">The existing test file shown to the model as an example, when one was found.</param>
internal sealed record TestSuggestion(RunRecord.SurvivorRow Row, string Verdict, string Explanation, string? Code, string? TestFile);

/// <summary>
/// <c>report suggest-tests</c>: asks a model (Claude, by default <see cref="ClaudeTestSuggester.DefaultModel"/>) to
/// propose a test for each surviving or uncovered mutant of an existing report, and writes the proposals to a
/// Markdown file. Nothing is sent unless this command runs; <c>--dry-run</c> writes the prompts instead.
/// </summary>
internal static class TestSuggestions
{
    /// <summary>How many mutants get a suggestion when <c>--max-suggestions</c> is not given.</summary>
    public const int DefaultMax = 10;

    /// <summary>The file written when <c>--output</c> is not given.</summary>
    public static string DefaultOutputPath => Path.Combine(".mutate", "suggested-tests.md");

    /// <summary>Requests in flight at once.</summary>
    private const int Parallelism = 4;

    /// <summary>Source files up to this many lines are sent whole; longer ones as a window around the mutant.</summary>
    private const int WholeFileLines = 400;

    private const int WindowLines = 60;

    private const int TestFileLines = 250;

    /// <summary>Lets tests replace the model.</summary>
    internal static Func<string, ITestSuggester> SuggesterFactory { get; set; } = model => new ClaudeTestSuggester(model);

    internal const string SystemPrompt = """
        You help developers strengthen their unit tests using mutation testing results.
        A mutant is a small change to the code under test. It "survived" when every test still passed with the change
        in place, or had "no coverage" when no test ran the changed code. Either way, the tests cannot tell the
        mutated code from the original.

        Write one test that passes on the original code and fails with the mutant in place.
        - Use the same language, test framework, assertion style, naming and namespace conventions as the example test
          file when one is given. Use only APIs visible in the source shown.
        - Prefer the smallest input that makes the original and mutated behavior differ, and assert on that difference.
        - Write a test method or function that can be pasted into the example test file (or a new test file, if no
          example is given), with any extra using/import lines it needs at the top of the code block.

        Answer in this form:
        1. One or two sentences on which input tells the original from the mutant, and what the test asserts.
        2. Exactly one fenced code block with the test.

        If no test can tell the two apart (the mutant is equivalent to the original), answer with a line starting with
        EQUIVALENT: followed by the reason, and no code block.
        """;

    /// <summary>Runs <c>report suggest-tests</c> on a report that has been read.</summary>
    public static async Task<int> RunAsync(CommandLine commandLine, string reportPath, MutationReport report, TextWriter output, TextWriter error, OutputFormat format, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commandLine);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        int max = DefaultMax;
        if (commandLine.Value("--max-suggestions") is { } maxText
            && (!int.TryParse(maxText, NumberStyles.Integer, CultureInfo.InvariantCulture, out max) || max < 1))
        {
            error.WriteLine($"--max-suggestions needs a whole number of 1 or more, not '{maxText}'.");
            return CliApp.UsageError;
        }

        Glob[] globs = [.. commandLine.Values("--file").Select(g => new Glob(g))];
        HashSet<string> ids = new(commandLine.Values("--mutant"), StringComparer.OrdinalIgnoreCase);
        RunRecord.SurvivorRow[] rows = [.. Candidates(report, globs, ids)];
        if (rows.Length == 0)
        {
            output.WriteLine(ids.Count > 0
                ? "None of those mutants survived or went uncovered: nothing to suggest."
                : "No surviving or uncovered mutants in the report: nothing to suggest.");
            return CliApp.Success;
        }

        int total = rows.Length;
        rows = [.. rows.Take(max)];
        string baseDirectory = Path.GetDirectoryName(Path.GetDirectoryName(reportPath)) ?? Directory.GetCurrentDirectory();
        bool dryRun = commandLine.Has("--dry-run");
        string model = commandLine.Value("--model") ?? ClaudeTestSuggester.DefaultModel;
        string outputPath = Path.GetFullPath(commandLine.Value("--output") ?? DefaultOutputPath);

        using ITestSuggester? suggester = dryRun ? null : SuggesterFactory(model);
        model = suggester?.Model ?? model;
        if (format == OutputFormat.Text)
        {
            output.WriteLine(dryRun
                ? $"Writing the prompts for {rows.Length} of {total} mutant(s); nothing is sent (--dry-run)."
                : $"Asking {model} for tests that kill {rows.Length} of {total} mutant(s)...");
        }

        var results = new TestSuggestion[rows.Length];
        var prompts = new TestSuggestionPrompt[rows.Length];
        var testFiles = new string?[rows.Length];
        var testFileCache = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (int i = 0; i < rows.Length; i++)
        {
            string? sourceRoot = SourceDirectory(rows[i].Project, baseDirectory);
            string key = rows[i].Project.Name + "\n" + rows[i].File.Path;
            if (!testFileCache.TryGetValue(key, out string? testFile))
            {
                testFileCache[key] = testFile = sourceRoot is null ? null : FindTestFile(sourceRoot, rows[i].File.Path);
            }

            testFiles[i] = testFile;
            prompts[i] = BuildPrompt(rows[i], sourceRoot, testFile);
        }

        using (var gate = new SemaphoreSlim(Parallelism))
        {
            await Task.WhenAll(Enumerable.Range(0, rows.Length).Select(async i =>
            {
                if (suggester is null)
                {
                    results[i] = new TestSuggestion(rows[i], "dry-run", prompts[i].User, null, testFiles[i]);
                    return;
                }

                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    string reply = await suggester.SuggestAsync(prompts[i], cancellationToken).ConfigureAwait(false);
                    results[i] = Parse(rows[i], reply, testFiles[i]);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    results[i] = new TestSuggestion(rows[i], "error", ClaudeTestSuggester.Explain(ex), null, testFiles[i]);
                }
                finally
                {
                    gate.Release();
                }
            })).ConfigureAwait(false);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        await File.WriteAllTextAsync(outputPath, Markdown(results, dryRun ? null : model, dryRun), cancellationToken).ConfigureAwait(false);

        int proposed = results.Count(r => r.Verdict == "test");
        int equivalent = results.Count(r => r.Verdict == "equivalent");
        int failed = results.Count(r => r.Verdict == "error");
        if (format == OutputFormat.Json)
        {
            output.Write(Json(results, dryRun ? null : model, outputPath, total));
        }
        else
        {
            foreach (TestSuggestion result in results)
            {
                Mutant m = result.Row.Mutant;
                string what = result.Verdict switch
                {
                    "test" => "test proposed",
                    "equivalent" => "looks equivalent",
                    "dry-run" => "prompt written",
                    _ => "failed: " + result.Explanation,
                };
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  #{m.Id,-5} {result.Row.File.Path}:{m.Location.StartLine}  {m.MutatorId}: {what}"));
            }

            output.WriteLine(dryRun
                ? $"Prompts written to {outputPath}."
                : $"{proposed} test(s) proposed, {equivalent} mutant(s) look equivalent, {failed} failed. Written to {outputPath}.");
            output.WriteLine("Review each test before adding it: run it on the original code (it must pass), then rerun mutate.net.");
        }

        return failed > 0 && failed == results.Length ? CliApp.Failure : CliApp.Success;
    }

    /// <summary>The surviving and uncovered mutants, filtered by file globs and ids; survivors first.</summary>
    internal static IEnumerable<RunRecord.SurvivorRow> Candidates(MutationReport report, IReadOnlyList<Glob> globs, IReadOnlySet<string> ids) =>
        report.Projects
            .SelectMany(p => p.Files.SelectMany(f => f.Mutants
                .Where(m => m.Status is MutantStatus.Survived or MutantStatus.NoCoverage)
                .Select(m => new RunRecord.SurvivorRow(p, f, m))))
            .Where(r => globs.Count == 0 || globs.Any(g => g.IsMatch(r.File.Path) || g.IsMatch(r.Project.Name + "/" + r.File.Path)))
            .Where(r => ids.Count == 0 || ids.Contains(r.Mutant.Id.ToString(CultureInfo.InvariantCulture)) || ids.Contains(r.Mutant.Key.ToString()))
            .OrderBy(r => r.Mutant.Status == MutantStatus.Survived ? 0 : 1)
            .ThenBy(r => r.Project.Name, StringComparer.Ordinal)
            .ThenBy(r => r.File.Path, StringComparer.Ordinal)
            .ThenBy(r => r.Mutant.Location.StartLine)
            .ThenBy(r => r.Mutant.Id);

    /// <summary>The folder the project's file paths are relative to, when it exists.</summary>
    internal static string? SourceDirectory(ReportProject project, string baseDirectory)
    {
        string path = Path.IsPathRooted(project.Path) ? project.Path : Path.Combine(baseDirectory, project.Path);
        if (File.Exists(path))
        {
            return Path.GetDirectoryName(path);
        }

        return Directory.Exists(path) ? path : null;
    }

    /// <summary>Builds the prompt for one mutant from its source and, when found, an existing test file.</summary>
    internal static TestSuggestionPrompt BuildPrompt(RunRecord.SurvivorRow row, string? sourceRoot, string? testFile)
    {
        ArgumentNullException.ThrowIfNull(row);
        Mutant mutant = row.Mutant;
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Language: {row.Project.Language}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Project: {row.Project.Name}");
        text.AppendLine(CultureInfo.InvariantCulture, $"File: {row.File.Path}, line {mutant.Location.StartLine}, column {mutant.Location.StartColumn}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Status: {(mutant.Status == MutantStatus.NoCoverage ? "no coverage (no test runs this code)" : "survived")}{(mutant.CoveringTests is { } covering ? $", {covering} test(s) run this code" : "")}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Mutator: {mutant.MutatorId}: {mutant.Description}");
        text.AppendLine();
        text.AppendLine("Original code:");
        AppendFenced(text, mutant.OriginalText);
        text.AppendLine("Mutated code:");
        AppendFenced(text, mutant.ReplacementText);

        string? sourcePath = sourceRoot is null ? null : Path.Combine(sourceRoot, row.File.Path);
        if (sourcePath is not null && File.Exists(sourcePath))
        {
            string[] lines = File.ReadAllLines(sourcePath);
            int first = 1, last = lines.Length;
            if (lines.Length > WholeFileLines)
            {
                first = Math.Max(1, mutant.Location.StartLine - WindowLines);
                last = Math.Min(lines.Length, mutant.Location.EndLine + WindowLines);
            }

            text.AppendLine(CultureInfo.InvariantCulture, $"Source of {row.File.Path} (lines {first}-{last}; the mutated line is marked with >>):");
            var source = new StringBuilder();
            for (int line = first; line <= last; line++)
            {
                bool mutated = line >= mutant.Location.StartLine && line <= mutant.Location.EndLine;
                source.AppendLine(CultureInfo.InvariantCulture, $"{(mutated ? ">>" : "  ")}{line,5}  {lines[line - 1]}");
            }

            AppendFenced(text, source.ToString().TrimEnd());
        }

        if (testFile is not null && File.Exists(testFile))
        {
            string[] lines = File.ReadAllLines(testFile);
            string shown = string.Join('\n', lines.Take(TestFileLines));
            string relative = sourceRoot is null ? Path.GetFileName(testFile) : Path.GetRelativePath(sourceRoot, testFile).Replace('\\', '/');
            text.AppendLine(CultureInfo.InvariantCulture, $"Example test file {relative}{(lines.Length > TestFileLines ? $" (first {TestFileLines} of {lines.Length} lines)" : "")}:");
            AppendFenced(text, shown);
        }
        else
        {
            text.AppendLine("No existing test file was found for this code; use the usual test framework for the language.");
        }

        return new TestSuggestionPrompt(SystemPrompt, text.ToString());
    }

    /// <summary>
    /// The test file that most likely tests <paramref name="file"/>: a file under the repository (the nearest folder
    /// above the project with a .git folder, else the project's parent folder) that looks like a test file, has a
    /// matching extension and names the source file's stem or a type it declares. The closest such file to the
    /// source wins; then one whose name contains the stem; then the one naming those most often.
    /// </summary>
    internal static string? FindTestFile(string sourceRoot, string file)
    {
        string stem = Path.GetFileNameWithoutExtension(file);
        string extension = Path.GetExtension(file);
        if (stem.Length == 0)
        {
            return null;
        }

        string root = RepositoryRoot(sourceRoot);
        string sourcePath = Path.GetFullPath(Path.Combine(sourceRoot, file));
        string[] names = [.. DeclaredNames(sourcePath).Prepend(stem).Distinct(StringComparer.Ordinal)];
        string[] extensions = extension switch
        {
            ".js" or ".mjs" or ".cjs" or ".jsx" or ".ts" or ".mts" or ".cts" or ".tsx" => [".js", ".mjs", ".cjs", ".jsx", ".ts", ".mts", ".cts", ".tsx"],
            _ => [extension],
        };

        string[] sourceSegments = Segments(Path.GetDirectoryName(sourcePath) ?? sourceRoot);
        string? best = null;
        (int Closeness, int NameMatch, int Mentions) bestRank = default;
        int seen = 0;
        foreach (string candidate in EnumerateFiles(root))
        {
            if (++seen > 20_000)
            {
                break;
            }

            if (!extensions.Contains(Path.GetExtension(candidate), StringComparer.OrdinalIgnoreCase)
                || !LooksLikeTest(Path.GetRelativePath(root, candidate))
                || string.Equals(Path.GetFullPath(candidate), sourcePath, StringComparison.Ordinal))
            {
                continue;
            }

            string content;
            try
            {
                if (new FileInfo(candidate).Length > 512 * 1024)
                {
                    continue;
                }

                content = File.ReadAllText(candidate);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            int mentions = names.Sum(n => WordOccurrences(content, n));
            if (mentions == 0)
            {
                continue;
            }

            string candidateName = Path.GetFileNameWithoutExtension(candidate);
            var rank = (
                Closeness: CommonPrefix(sourceSegments, Segments(Path.GetDirectoryName(candidate) ?? root)),
                NameMatch: names.Any(n => candidateName.Contains(n, StringComparison.OrdinalIgnoreCase)) ? 1 : 0,
                Mentions: mentions);
            if (best is null || rank.CompareTo(bestRank) > 0)
            {
                best = candidate;
                bestRank = rank;
            }
        }

        return best;
    }

    /// <summary>Type and module names a source file declares (class, struct, record, interface, enum, type, module, object, trait, impl).</summary>
    private static IEnumerable<string> DeclaredNames(string sourcePath)
    {
        string text;
        try
        {
            text = File.ReadAllText(sourcePath);
        }
        catch (IOException)
        {
            yield break;
        }
        catch (UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (System.Text.RegularExpressions.Match match in s_declaration.Matches(text))
        {
            yield return match.Groups[1].Value;
        }
    }

    private static readonly System.Text.RegularExpressions.Regex s_declaration = new(
        @"\b(?:class|struct|record|interface|enum|type|module|object|trait|impl)\s+([A-Z][A-Za-z0-9_]{2,})",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static string[] Segments(string directory) =>
        Path.GetFullPath(directory).Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

    private static int CommonPrefix(string[] a, string[] b)
    {
        int count = 0;
        while (count < a.Length && count < b.Length && string.Equals(a[count], b[count], StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static string RepositoryRoot(string sourceRoot)
    {
        for (var directory = new DirectoryInfo(Path.GetFullPath(sourceRoot)); directory is not null; directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")) || File.Exists(Path.Combine(directory.FullName, ".git")))
            {
                return directory.FullName;
            }
        }

        return Directory.GetParent(Path.GetFullPath(sourceRoot))?.FullName ?? sourceRoot;
    }

    private static readonly HashSet<string> s_skippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".mutate", "bin", "obj", "node_modules", "target", "dist", "build", "out", "__pycache__", ".venv", "venv", "vendor", "packages", ".vs", ".idea",
    };

    private static IEnumerable<string> EnumerateFiles(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            string[] files, folders;
            try
            {
                files = Directory.GetFiles(directory);
                folders = Directory.GetDirectories(directory);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            Array.Sort(files, StringComparer.Ordinal);
            foreach (string file in files)
            {
                yield return file;
            }

            Array.Sort(folders, StringComparer.Ordinal);
            for (int i = folders.Length - 1; i >= 0; i--)
            {
                if (!s_skippedFolders.Contains(Path.GetFileName(folders[i])))
                {
                    pending.Push(folders[i]);
                }
            }
        }
    }

    private static bool LooksLikeTest(string relativePath)
    {
        string path = relativePath.Replace('\\', '/');
        string name = Path.GetFileName(path);
        return path.Contains("test", StringComparison.OrdinalIgnoreCase)
            || path.Contains("spec", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("_test.go", StringComparison.Ordinal);
    }

    private static int WordOccurrences(string text, string value)
    {
        int count = 0;
        for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            int after = index + value.Length;
            if ((index == 0 || !IsWordChar(text[index - 1])) && (after == text.Length || !IsWordChar(text[after])))
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>Reads the model's reply: an EQUIVALENT: line, or an explanation and a fenced code block.</summary>
    internal static TestSuggestion Parse(RunRecord.SurvivorRow row, string reply, string? testFile)
    {
        string text = reply.Trim();
        int equivalent = text.IndexOf("EQUIVALENT:", StringComparison.Ordinal);
        int fence = text.IndexOf("```", StringComparison.Ordinal);
        if (equivalent >= 0 && (fence < 0 || equivalent < fence))
        {
            return new TestSuggestion(row, "equivalent", text[(equivalent + "EQUIVALENT:".Length)..].Trim(), null, testFile);
        }

        if (fence < 0)
        {
            return text.Length == 0
                ? new TestSuggestion(row, "error", "the model's reply was empty", null, testFile)
                : new TestSuggestion(row, "error", "the model's reply had no code block: " + Shorten(text), null, testFile);
        }

        int codeStart = text.IndexOf('\n', fence);
        int close = codeStart < 0 ? -1 : text.IndexOf("\n```", codeStart, StringComparison.Ordinal);
        string code = codeStart < 0 ? "" : close < 0 ? text[(codeStart + 1)..] : text[(codeStart + 1)..close];
        string explanation = text[..fence].Trim();
        return new TestSuggestion(row, "test", explanation, code.TrimEnd(), testFile);
    }

    private static string Shorten(string text) => text.Length <= 200 ? text : text[..200] + "...";

    /// <summary>The Markdown file with every suggestion.</summary>
    internal static string Markdown(IReadOnlyList<TestSuggestion> results, string? model, bool dryRun)
    {
        var text = new StringBuilder();
        text.AppendLine("# Suggested tests for surviving mutants");
        text.AppendLine();
        text.AppendLine(dryRun
            ? "These are the prompts `report suggest-tests` would send (`--dry-run`); nothing was sent."
            : $"Proposed by {model}. Review each test before adding it: it must pass on the original code, and the mutant should be killed when you run mutate.net again.");
        foreach (TestSuggestion result in results)
        {
            Mutant m = result.Row.Mutant;
            text.AppendLine();
            text.AppendLine(CultureInfo.InvariantCulture, $"## #{m.Id} {result.Row.Project.Name}/{result.Row.File.Path}:{m.Location.StartLine}");
            text.AppendLine();
            text.AppendLine(CultureInfo.InvariantCulture, $"- Mutator: `{m.MutatorId}` ({m.Description}), {(m.Status == MutantStatus.NoCoverage ? "no coverage" : "survived")}");
            text.AppendLine(CultureInfo.InvariantCulture, $"- Change: `{OneLine(m.OriginalText)}` → `{OneLine(m.ReplacementText)}`");
            if (result.TestFile is { } testFile)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"- Example test file: `{Relative(testFile)}`");
            }

            text.AppendLine();
            switch (result.Verdict)
            {
                case "test":
                    if (result.Explanation.Length > 0)
                    {
                        text.AppendLine(result.Explanation);
                        text.AppendLine();
                    }

                    AppendFenced(text, result.Code ?? "", Fence(result.Row.Project.Language));
                    break;
                case "equivalent":
                    text.AppendLine(CultureInfo.InvariantCulture, $"Looks equivalent: {result.Explanation}");
                    break;
                case "dry-run":
                    text.AppendLine("<details><summary>Prompt</summary>");
                    text.AppendLine();
                    AppendFenced(text, result.Explanation, "text");
                    text.AppendLine("</details>");
                    break;
                default:
                    text.AppendLine(CultureInfo.InvariantCulture, $"No suggestion: {result.Explanation}");
                    break;
            }
        }

        return text.ToString();
    }

    private static string Json(IReadOnlyList<TestSuggestion> results, string? model, string outputPath, int total)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, RunRecord.JsonOptions))
        {
            json.WriteStartObject();
            if (model is not null)
            {
                json.WriteString("model", model);
            }

            json.WriteString("output", outputPath);
            json.WriteNumber("candidates", total);
            json.WriteStartArray("suggestions");
            foreach (TestSuggestion result in results)
            {
                Mutant m = result.Row.Mutant;
                json.WriteStartObject();
                json.WriteNumber("id", m.Id);
                json.WriteString("key", m.Key.ToString());
                json.WriteString("project", result.Row.Project.Name);
                json.WriteString("file", result.Row.File.Path);
                json.WriteNumber("line", m.Location.StartLine);
                json.WriteString("mutator", m.MutatorId);
                json.WriteString("status", m.Status.ToString());
                json.WriteString("verdict", result.Verdict);
                json.WriteString(result.Verdict == "dry-run" ? "prompt" : "explanation", result.Explanation);
                if (result.Code is { } code)
                {
                    json.WriteString("code", code);
                }

                if (result.TestFile is { } testFile)
                {
                    json.WriteString("testFile", Relative(testFile));
                }

                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + Environment.NewLine;
    }

    private static string Relative(string path) => Path.GetRelativePath(Directory.GetCurrentDirectory(), path).Replace('\\', '/');

    private static string Fence(string language) => language switch
    {
        "csharp" => "csharp",
        "fsharp" => "fsharp",
        "javascript" => "ts",
        "rust" => "rust",
        "go" => "go",
        "python" => "python",
        _ => "",
    };

    private static void AppendFenced(StringBuilder text, string content, string info = "")
    {
        string fence = "```";
        while (content.Contains(fence, StringComparison.Ordinal))
        {
            fence += "`";
        }

        text.AppendLine(fence + info);
        text.AppendLine(content);
        text.AppendLine(fence);
    }

    private static string OneLine(string text) =>
        string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim())).Replace("`", "'", StringComparison.Ordinal);
}

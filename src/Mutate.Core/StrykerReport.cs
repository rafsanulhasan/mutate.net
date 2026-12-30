using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MutateNet.Core;

/// <summary>
/// The mutation-testing-report-schema report (schema version 2) that Stryker writes and that the
/// mutation-testing-elements HTML viewer, the Stryker dashboard and other tools read. Built from the
/// language-neutral <see cref="MutationReport"/>, so every language module gets it.
/// </summary>
public sealed class StrykerReport
{
    /// <summary>The file name the reporter writes.</summary>
    public const string FileName = "mutation-report.json";

    /// <summary>The schema version: always "2".</summary>
    public string SchemaVersion { get; init; } = "2";

    /// <summary>The score thresholds.</summary>
    public required StrykerThresholds Thresholds { get; init; }

    /// <summary>The folder the file paths are relative to.</summary>
    public string? ProjectRoot { get; init; }

    /// <summary>Mutated files by path (forward slashes, relative to <see cref="ProjectRoot"/>).</summary>
    public required SortedDictionary<string, StrykerFile> Files { get; init; }

    /// <summary>Tests by file; mutate.net does not know a test's file, so they all sit under the empty path.</summary>
    public SortedDictionary<string, StrykerTestFile>? TestFiles { get; init; }

    /// <summary>The tool that wrote the report.</summary>
    public required StrykerFramework Framework { get; init; }

    /// <summary>
    /// Builds the report. <paramref name="readSource"/> returns a file's text by its path in the report (null
    /// when it cannot be read; the source is then empty).
    /// </summary>
    public static StrykerReport Create(MutationReport report, MutationThresholds thresholds, Func<ReportProject, string, string?> readSource)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(thresholds);
        ArgumentNullException.ThrowIfNull(readSource);

        string? root = CommonRoot([.. report.Projects.Select(p => ProjectDirectory(p.Path))]);
        var files = new SortedDictionary<string, StrykerFile>(StringComparer.Ordinal);
        var tests = new SortedSet<string>(StringComparer.Ordinal);
        foreach (ReportProject project in report.Projects)
        {
            string directory = ProjectDirectory(project.Path);
            foreach (ReportFile file in project.Files)
            {
                string key = FileKey(root, directory, file.Path);
                var mutants = new List<StrykerMutant>(file.Mutants.Count);
                foreach (Mutant mutant in file.Mutants)
                {
                    if (mutant.KillingTest is { } killer)
                    {
                        tests.Add(killer);
                    }

                    mutants.Add(ToSchema(mutant));
                }

                if (files.TryGetValue(key, out StrykerFile? existing))
                {
                    existing.Mutants.AddRange(mutants);
                }
                else
                {
                    files[key] = new StrykerFile
                    {
                        Language = Language(file.Path, project.Language),
                        Source = readSource(project, file.Path) ?? "",
                        Mutants = mutants,
                    };
                }
            }
        }

        return new StrykerReport
        {
            Thresholds = new StrykerThresholds(thresholds.High, thresholds.Low),
            ProjectRoot = root,
            Files = files,
            TestFiles = tests.Count == 0 ? null : new SortedDictionary<string, StrykerTestFile>(StringComparer.Ordinal)
            {
                [""] = new StrykerTestFile([.. tests.Select(t => new StrykerTest(t, t))]),
            },
            Framework = new StrykerFramework("mutate.net", report.ToolVersion),
        };
    }

    /// <summary>Writes the report as indented JSON.</summary>
    public Task WriteAsync(Stream stream, CancellationToken cancellationToken) =>
        JsonSerializer.SerializeAsync(stream, this, StrykerReportJsonContext.Default.StrykerReport, cancellationToken);

    /// <summary>The report as a JSON string.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, StrykerReportJsonContext.Default.StrykerReport);

    /// <summary>The schema's name for a mutate.net outcome. It has none for a hit limit, which is a Timeout there; the status reason tells them apart.</summary>
    public static string Status(MutantStatus status) => status switch
    {
        MutantStatus.Killed => "Killed",
        MutantStatus.Survived => "Survived",
        MutantStatus.Timeout or MutantStatus.HitLimit => "Timeout",
        MutantStatus.NoCoverage => "NoCoverage",
        MutantStatus.CompileError => "CompileError",
        MutantStatus.RuntimeError => "RuntimeError",
        // It has no word for it either; ignored mutants are outside its score as well, and the status reason says why.
        MutantStatus.Ignored or MutantStatus.Unconfirmed => "Ignored",
        _ => "Pending",
    };

    private static StrykerMutant ToSchema(Mutant mutant) => new()
    {
        Id = mutant.Id.ToString(CultureInfo.InvariantCulture),
        MutatorName = mutant.MutatorId,
        Description = mutant.Description,
        Replacement = mutant.ReplacementText,
        Location = new StrykerLocation(
            new StrykerPosition(mutant.Location.StartLine, mutant.Location.StartColumn),
            new StrykerPosition(mutant.Location.EndLine, mutant.Location.EndColumn)),
        Status = Status(mutant.Status),
        StatusReason = mutant.StatusReason,
        KilledBy = mutant.KillingTest is { } killer ? [killer] : null,
        // Every covering test ran against a survivor; a killed mutant stops at its first failing test.
        TestsCompleted = mutant.Status == MutantStatus.Survived ? mutant.CoveringTests : null,
        Static = mutant.Static ? true : null,
    };

    private static string Language(string path, string projectLanguage) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cs" => "csharp",
        ".razor" or ".cshtml" => "cshtml",
        ".ts" or ".tsx" or ".mts" or ".cts" => "typescript",
        ".js" or ".jsx" or ".mjs" or ".cjs" => "javascript",
        ".rs" => "rust",
        ".go" => "go",
        ".py" => "python",
        ".java" => "java",
        ".c" => "c",
        ".cc" or ".cpp" or ".cxx" or ".c++" or ".hh" or ".hpp" or ".hxx" or ".h++" => "cpp",
        ".s" or ".asm" or ".nasm" => "asm",
        ".php" => "php",
        _ => projectLanguage,
    };

    private static string ProjectDirectory(string projectPath) =>
        Path.GetDirectoryName(Path.GetFullPath(projectPath)) ?? Path.GetFullPath(projectPath);

    private static string FileKey(string? root, string projectDirectory, string file)
    {
        if (root is null || Path.IsPathRooted(file) && !IsUnder(Path.GetFullPath(file), root))
        {
            return file.Replace('\\', '/');
        }

        string full = Path.GetFullPath(Path.Combine(projectDirectory, file));
        return Path.GetRelativePath(root, full).Replace('\\', '/');
    }

    private static bool IsUnder(string path, string root) =>
        path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>The deepest folder that holds every project folder; null when there is none.</summary>
    private static string? CommonRoot(string[] directories)
    {
        string? root = directories is [string first, ..] ? first : null;
        while (root is not null && !Array.TrueForAll(directories, directory => directory == root || IsUnder(directory, root)))
        {
            root = Path.GetDirectoryName(root);
        }

        return root;
    }
}

/// <summary>The score thresholds in the report.</summary>
public sealed record StrykerThresholds(double High, double Low);

/// <summary>The tool that wrote the report.</summary>
public sealed record StrykerFramework(string Name, string Version);

/// <summary>A mutated file.</summary>
public sealed class StrykerFile
{
    /// <summary>The language, for syntax highlighting: csharp, typescript, javascript, rust, go, python.</summary>
    public required string Language { get; init; }

    /// <summary>The file's full text.</summary>
    public required string Source { get; init; }

    /// <summary>The file's mutants.</summary>
    public required List<StrykerMutant> Mutants { get; init; }
}

/// <summary>A mutant in the schema's form.</summary>
public sealed class StrykerMutant
{
    /// <summary>The mutant id, unique in the report.</summary>
    public required string Id { get; init; }

    /// <summary>The mutator that made it.</summary>
    public required string MutatorName { get; init; }

    /// <summary>A description of the change.</summary>
    public string? Description { get; init; }

    /// <summary>The replacement code.</summary>
    public string? Replacement { get; init; }

    /// <summary>Where the original code is; 1-based, end column exclusive.</summary>
    public required StrykerLocation Location { get; init; }

    /// <summary>Killed, Survived, NoCoverage, CompileError, RuntimeError, Timeout, Ignored or Pending.</summary>
    public required string Status { get; init; }

    /// <summary>Why the mutant has its status, when that needs explaining.</summary>
    public string? StatusReason { get; init; }

    /// <summary>Ids of the tests that cover the mutant (not recorded by mutate.net; only the count is).</summary>
    public List<string>? CoveredBy { get; init; }

    /// <summary>Ids of the tests that killed the mutant.</summary>
    public List<string>? KilledBy { get; init; }

    /// <summary>How many tests ran against the mutant.</summary>
    public int? TestsCompleted { get; init; }

    /// <summary>True for a mutant in code that runs once per process (static initialization).</summary>
    public bool? Static { get; init; }
}

/// <summary>A span in a file.</summary>
public sealed record StrykerLocation(StrykerPosition Start, StrykerPosition End);

/// <summary>A 1-based line and column.</summary>
public sealed record StrykerPosition(int Line, int Column);

/// <summary>The tests of one test file.</summary>
public sealed record StrykerTestFile(IReadOnlyList<StrykerTest> Tests);

/// <summary>A test: its id and name (both the test's full name in mutate.net).</summary>
public sealed record StrykerTest(string Id, string Name);

/// <summary>Source-generated JSON metadata for the Stryker report, so serialization is reflection-free and AOT-safe.</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(StrykerReport))]
public sealed partial class StrykerReportJsonContext : JsonSerializerContext;

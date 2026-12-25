using System.Diagnostics;
using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.JavaScript;

/// <summary>
/// The JavaScript/TypeScript language module. The mutate-js engine parses the sources with Babel, generates the
/// mutants and numbers them; nothing is compiled ahead of time, because the test runner instruments each file
/// as Vite loads it. The artifact is therefore the project directory itself.
/// </summary>
public sealed class JavaScriptLanguageModule(NodeEngine engine) : ILanguageModule
{
    private IReadOnlyList<MutatorDescriptor>? _mutators;

    /// <summary>The project file name that marks a JavaScript/TypeScript project.</summary>
    public const string ProjectFileName = "package.json";

    /// <summary>The <see cref="Checker"/> that type-checks mutants with the project's own TypeScript.</summary>
    public const string TypeScriptChecker = "typescript";

    /// <summary>
    /// The checker to run over the mutants before they are tested: <see cref="TypeScriptChecker"/> or null for none.
    /// Mutants it rejects are <see cref="MutantStatus.CompileError"/>.
    /// </summary>
    public string? Checker { get; init; }

    /// <summary>What the checker did in the last build, or null when no checker ran.</summary>
    public TypeScriptCheck? LastCheck { get; private set; }

    /// <inheritdoc />
    public string Language => "javascript";

    /// <summary>The engine this module runs.</summary>
    public NodeEngine Engine => engine;

    /// <inheritdoc />
    public IReadOnlyList<MutatorDescriptor> Mutators => _mutators ??= LoadMutators();

    /// <summary>True when <paramref name="projectPath"/> names a package.json (or a folder that has one).</summary>
    public static bool IsProject(string projectPath) =>
        string.Equals(Path.GetFileName(projectPath), ProjectFileName, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public async Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string root = ProjectRoot(request.ProjectPath);
        var timings = new PhaseTimings();
        string json;
        long start = Stopwatch.GetTimestamp();
        ResourceUse before = ResourceUse.Now();
        try
        {
            json = await engine.RunAsync(root, ["instrument", .. NodeEngine.FilterArguments(root, request.Filter), .. CheckerArguments()], cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            return Failed(request, root, timings, ex.Message);
        }

        TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
        ResourceUse use = ResourceUse.Now() - before;
        (List<Mutant> mutants, List<string> errors) = Parse(json);
        LastCheck = ParseCheck(json);
        if (LastCheck is { } check)
        {
            // One engine run does both; the checker's own time is its phase.
            timings.Add("analyze", elapsed - check.Duration, use);
            timings.Add("typecheck", check.Duration);
        }
        else
        {
            timings.Add("analyze", elapsed, use);
        }

        return new MutationBuildResult
        {
            ProjectName = ProjectName(root),
            ProjectPath = Path.Combine(root, ProjectFileName),
            Language = Language,
            Mutants = mutants,
            ArtifactPath = root,
            Errors = errors,
            Timings = timings,
        };
    }

    /// <summary>The engine arguments that turn the checker on.</summary>
    internal IEnumerable<string> CheckerArguments() => Checker is { } checker ? ["--checker", checker] : [];

    /// <summary>Reads the checker's part of the engine's instrument output.</summary>
    internal static TypeScriptCheck? ParseCheck(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return TypeScriptCheck.Parse(document.RootElement);
    }

    /// <summary>The folder of a package.json, or the folder itself.</summary>
    internal static string ProjectRoot(string projectPath) =>
        Path.GetFullPath(IsProject(projectPath) ? Path.GetDirectoryName(Path.GetFullPath(projectPath))! : projectPath);

    /// <summary>Reads the engine's instrument output.</summary>
    internal static (List<Mutant> Mutants, List<string> Errors) Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement rootElement = document.RootElement;
        var errors = rootElement.TryGetProperty("errors", out JsonElement e) ? e.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : [];
        var mutants = new List<Mutant>();
        foreach (JsonElement m in rootElement.GetProperty("mutants").EnumerateArray())
        {
            JsonElement location = m.GetProperty("location");
            // Pending, the default, when the engine says something new.
            _ = Enum.TryParse(m.GetProperty("status").GetString(), out MutantStatus status);
            mutants.Add(new Mutant
            {
                Id = m.GetProperty("id").GetInt32(),
                Key = MutantKey.Parse(m.GetProperty("key").GetString()!),
                MutatorId = m.GetProperty("mutatorId").GetString()!,
                Description = m.GetProperty("description").GetString()!,
                FilePath = m.GetProperty("filePath").GetString()!,
                Location = new SourceLocation(
                    location.GetProperty("startLine").GetInt32(),
                    location.GetProperty("startColumn").GetInt32(),
                    location.GetProperty("endLine").GetInt32(),
                    location.GetProperty("endColumn").GetInt32(),
                    location.GetProperty("spanStart").GetInt32(),
                    location.GetProperty("spanLength").GetInt32()),
                OriginalText = m.GetProperty("originalText").GetString()!,
                ReplacementText = m.GetProperty("replacementText").GetString()!,
                Status = status,
                StatusReason = m.TryGetProperty("statusReason", out JsonElement reason) ? reason.GetString() : null,
                RunsOncePerProcess = m.TryGetProperty("static", out JsonElement isStatic) && isStatic.GetBoolean(),
            });
        }

        return (mutants, errors);
    }

    private static string ProjectName(string root)
    {
        try
        {
            using JsonDocument package = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, ProjectFileName)));
            if (package.RootElement.TryGetProperty("name", out JsonElement name) && name.GetString() is { Length: > 0 } text)
            {
                return text;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // Fall back to the folder name.
        }

        return Path.GetFileName(root);
    }

    private MutationBuildResult Failed(MutationBuildRequest request, string root, PhaseTimings timings, string error) => new()
    {
        ProjectName = Path.GetFileName(root),
        ProjectPath = request.ProjectPath,
        Language = Language,
        Mutants = [],
        Errors = [error],
        Timings = timings,
    };

    private IReadOnlyList<MutatorDescriptor> LoadMutators()
    {
        string output = engine.RunAsync(Directory.GetCurrentDirectory(), ["list-mutators"], CancellationToken.None).GetAwaiter().GetResult();
        return
        [
            .. output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => line.Split('\t', 2))
                .Select(parts => new MutatorDescriptor(parts[0], parts[0].Split('.')[0], parts.Length > 1 ? parts[1] : parts[0])),
        ];
    }
}

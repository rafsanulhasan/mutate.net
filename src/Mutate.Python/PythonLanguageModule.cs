using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.Python;

/// <summary>
/// The Python language module. The mutate-py-core engine parses the project with tree-sitter and writes every
/// mutant into a copy of it behind <c>__mutate__(id)</c>, imported from a runtime module mutate.net adds to the
/// copy's path. Python compiles each instrumented file; a mutant that does not compile is found from the error's
/// position, left out and marked a compile error, and the files are written again. The artifact is the copy.
/// </summary>
public sealed class PythonLanguageModule(PythonEngine engine) : ILanguageModule
{
    private const int MaxBuilds = 10;
    private IReadOnlyList<MutatorDescriptor>? _mutators;

    /// <summary>The project file name that marks a Python project.</summary>
    public const string ProjectFileName = "pyproject.toml";

    /// <summary>The project file older projects have instead.</summary>
    public const string SetupFileName = "setup.py";

    /// <inheritdoc />
    public string Language => "python";

    /// <summary>The engine and Python this module runs.</summary>
    public PythonEngine Engine => engine;

    /// <summary>The instrumented copy of the project.</summary>
    public string? SandboxDirectory { get; private set; }

    /// <summary>The folder with the runtime and the pytest plugin.</summary>
    public string? RuntimeDirectory { get; private set; }

    /// <summary>The project's own folder (the one with pyproject.toml).</summary>
    public string? ProjectRoot { get; private set; }

    /// <summary>The lines each mutant spans, per file, for coverage through sys.monitoring.</summary>
    public string? MutantMapFile { get; private set; }

    /// <summary>Writes {"files": {path: [[id, first line, last line], ...]}} for the mutants that can still run.</summary>
    internal static async Task WriteMutantMapAsync(string path, IEnumerable<Mutant> mutants, CancellationToken cancellationToken)
    {
        await using FileStream stream = File.Create(path);
        await using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject();
        writer.WriteStartObject("files");
        foreach (IGrouping<string, Mutant> file in mutants.Where(m => m.Status != MutantStatus.CompileError).GroupBy(m => m.FilePath, StringComparer.Ordinal))
        {
            writer.WriteStartArray(file.Key.Replace('\\', '/'));
            foreach (Mutant mutant in file)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(mutant.Id);
                writer.WriteNumberValue(mutant.Location.StartLine);
                writer.WriteNumberValue(Math.Max(mutant.Location.StartLine, mutant.Location.EndLine));
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public IReadOnlyList<MutatorDescriptor> Mutators => _mutators ??= LoadMutators();

    /// <summary>True when <paramref name="projectPath"/> names a pyproject.toml or setup.py.</summary>
    public static bool IsProject(string projectPath) =>
        Path.GetFileName(projectPath) is { } name
        && (string.Equals(name, ProjectFileName, StringComparison.OrdinalIgnoreCase) || string.Equals(name, SetupFileName, StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc />
    public async Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string manifest = Path.GetFullPath(IsProject(request.ProjectPath) ? request.ProjectPath : Path.Combine(request.ProjectPath, ProjectFileName));
        string root = Path.GetDirectoryName(manifest)!;
        var timings = new PhaseTimings();
        string work = Path.Combine(Path.GetFullPath(request.OutputDirectory), "python");
        string sandbox = Path.Combine(work, "src");
        string runtime = Path.Combine(work, "runtime");

        using (timings.Measure("copy"))
        {
            if (Directory.Exists(sandbox))
            {
                Directory.Delete(sandbox, recursive: true);
            }

            Copy(root, sandbox, Path.GetFullPath(request.OutputDirectory));
            Directory.CreateDirectory(runtime);
            foreach (string name in new[] { "__mutate_runtime__.py", "__mutate_plugin__.py", "__mutate_compile__.py" })
            {
                await File.WriteAllTextAsync(Path.Combine(runtime, name), Resource(name), cancellationToken).ConfigureAwait(false);
            }
        }

        string? missing = await CheckPytestAsync(sandbox, cancellationToken).ConfigureAwait(false);
        if (missing is not null)
        {
            return Failed(request, root, timings, missing);
        }

        var skipped = new Dictionary<int, string>();
        List<Mutant> mutants;
        for (int build = 1; ; build++)
        {
            string json;
            long start = Stopwatch.GetTimestamp();
            ResourceUse before = ResourceUse.Now();
            try
            {
                json = await engine.RunCoreAsync(
                    ["instrument", "--root", root, "--out", sandbox, .. PythonEngine.FilterArguments(request.Filter), "--skip", string.Join(',', skipped.Keys)],
                    root,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                return Failed(request, root, timings, ex.Message);
            }

            timings.Add(build == 1 ? "analyze" : $"analyze {build}", Stopwatch.GetElapsedTime(start), ResourceUse.Now() - before);
            (mutants, List<string> engineErrors, Dictionary<string, List<(int Id, int Start, int End)>> placed) = Parse(json);
            if (engineErrors.Count > 0)
            {
                return Failed(request, root, timings, [.. engineErrors]);
            }

            List<CompileError> errors;
            using (timings.Measure(build == 1 ? "compile" : $"compile {build}"))
            {
                errors = await CompileAsync([.. placed.Keys], sandbox, runtime, cancellationToken).ConfigureAwait(false);
            }

            if (errors.Count == 0)
            {
                break;
            }

            Dictionary<int, string> blamed = Blame(errors, placed, sandbox);
            if (blamed.Count == 0 || build == MaxBuilds)
            {
                return Failed(request, root, timings, ["The mutated project does not compile, and the errors are not in a mutant:", .. errors.Take(10).Select(e => e.ToString())]);
            }

            foreach ((int id, string message) in blamed)
            {
                skipped.TryAdd(id, message);
            }
        }

        foreach (Mutant mutant in mutants)
        {
            if (skipped.TryGetValue(mutant.Id, out string? reason))
            {
                mutant.Status = MutantStatus.CompileError;
                mutant.StatusReason = reason;
            }
        }

        SandboxDirectory = sandbox;
        RuntimeDirectory = runtime;
        ProjectRoot = root;
        MutantMapFile = Path.Combine(runtime, "mutants.json");
        await WriteMutantMapAsync(MutantMapFile, mutants, cancellationToken).ConfigureAwait(false);
        return new MutationBuildResult
        {
            ProjectName = ProjectName(manifest) ?? Path.GetFileName(root),
            ProjectPath = manifest,
            Language = Language,
            Mutants = mutants,
            ArtifactPath = sandbox,
            Timings = timings,
        };
    }

    /// <summary>The environment Python runs the copy's tests with: the runtime and the copy come first on its path.</summary>
    public static Dictionary<string, string?> Environment(string sandbox, string runtime)
    {
        var path = new List<string> { runtime };
        string source = Path.Combine(sandbox, "src");
        if (Directory.Exists(source))
        {
            path.Add(source);
        }

        path.Add(sandbox);
        if (System.Environment.GetEnvironmentVariable("PYTHONPATH") is { Length: > 0 } existing)
        {
            path.Add(existing);
        }

        return new Dictionary<string, string?>
        {
            ["PYTHONPATH"] = string.Join(Path.PathSeparator, path),
            ["PYTHONIOENCODING"] = "utf-8",
            ["PYTHONUTF8"] = "1",
            ["MUTATE_ACTIVE"] = null,
            ["MUTATE_COVERAGE"] = null,
            ["MUTATE_WORKER"] = null,
            ["MUTATE_COVERAGE_MODE"] = null,
            ["MUTATE_MAP"] = null,
            ["MUTATE_ROOT"] = null,
        };
    }

    private async Task<string?> CheckPytestAsync(string sandbox, CancellationToken cancellationToken)
    {
        ProcessResult result = await ProcessRunner.RunAsync(engine.PythonPath, ["-c", "import pytest"], sandbox, null, TimeSpan.FromMinutes(1), cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0
            ? null
            : $"pytest is not installed for {engine.PythonPath}. Install it with: \"{engine.PythonPath}\" -m pip install pytest";
    }

    private async Task<List<CompileError>> CompileAsync(IReadOnlyList<string> files, string sandbox, string runtime, CancellationToken cancellationToken)
    {
        if (files.Count == 0)
        {
            return [];
        }

        ProcessResult result = await ProcessRunner.RunAsync(
            engine.PythonPath,
            [Path.Combine(runtime, "__mutate_compile__.py"), .. files],
            sandbox,
            Environment(sandbox, runtime),
            null,
            cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            return [new CompileError("", 0, 0, (result.Error + result.Output).Trim())];
        }

        using JsonDocument document = JsonDocument.Parse(result.Output);
        return [.. document.RootElement.EnumerateArray().Select(e => new CompileError(
            e.GetProperty("file").GetString() ?? "",
            e.GetProperty("line").GetInt32(),
            e.GetProperty("column").GetInt32(),
            e.GetProperty("message").GetString() ?? ""))];
    }

    /// <summary>The mutants whose code an error points into (or, failing that, sits on the error's line), with the error.</summary>
    internal static Dictionary<int, string> Blame(
        IReadOnlyList<CompileError> errors,
        IReadOnlyDictionary<string, List<(int Id, int Start, int End)>> placed,
        string sandbox)
    {
        var blamed = new Dictionary<int, string>();
        foreach (CompileError error in errors)
        {
            if (!placed.TryGetValue(error.File.Replace('\\', '/'), out List<(int Id, int Start, int End)>? ranges))
            {
                continue;
            }

            string path = Path.Combine(sandbox, error.File);
            byte[] bytes = File.Exists(path) ? File.ReadAllBytes(path) : [];
            (int lineStart, int lineEnd) = Line(bytes, error.Line);
            if (lineStart < 0)
            {
                continue;
            }

            // Python counts columns in characters, from 1.
            string line = Encoding.UTF8.GetString(bytes, lineStart, lineEnd - lineStart);
            int characters = Math.Clamp(error.Column - 1, 0, line.Length);
            int at = lineStart + Encoding.UTF8.GetByteCount(line.AsSpan(0, characters));
            var inside = ranges.Where(r => r.Start <= at && at < r.End).ToList();
            if (inside.Count == 0)
            {
                inside = [.. ranges.Where(r => r.Start < lineEnd && r.End > lineStart)];
            }

            if (inside.Count > 0)
            {
                blamed.TryAdd(inside.MinBy(r => r.End - r.Start).Id, error.ToString());
            }
        }

        return blamed;
    }

    private static (int Start, int End) Line(byte[] bytes, int line)
    {
        int start = 0;
        for (int current = 1; current < line; current++)
        {
            int next = Array.IndexOf(bytes, (byte)'\n', start);
            if (next < 0)
            {
                return (-1, -1);
            }

            start = next + 1;
        }

        int end = Array.IndexOf(bytes, (byte)'\n', start);
        return (start, end < 0 ? bytes.Length : end);
    }

    /// <summary>Reads the engine's instrument output.</summary>
    internal static (List<Mutant> Mutants, List<string> Errors, Dictionary<string, List<(int Id, int Start, int End)>> Placed) Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        List<string> errors = [.. root.GetProperty("errors").EnumerateArray().Select(x => x.GetString() ?? "")];
        var mutants = new List<Mutant>();
        foreach (JsonElement m in root.GetProperty("mutants").EnumerateArray())
        {
            JsonElement location = m.GetProperty("location");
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
                RunsOncePerProcess = m.TryGetProperty("static", out JsonElement isStatic) && isStatic.GetBoolean(),
                Status = MutantStatus.Pending,
            });
        }

        var placed = new Dictionary<string, List<(int, int, int)>>(StringComparer.Ordinal);
        foreach (JsonProperty file in root.GetProperty("placed").EnumerateObject())
        {
            placed[file.Name] = [.. file.Value.EnumerateArray().Select(p => (p[0].GetInt32(), p[1].GetInt32(), p[2].GetInt32()))];
        }

        return (mutants, errors, placed);
    }

    /// <summary>The project name from pyproject.toml's [project] table.</summary>
    private static string? ProjectName(string manifest)
    {
        if (!File.Exists(manifest) || !manifest.EndsWith(".toml", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        bool inProject = false;
        foreach (string line in File.ReadLines(manifest, Encoding.UTF8))
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith('['))
            {
                inProject = trimmed == "[project]";
            }
            else if (inProject && trimmed.StartsWith("name", StringComparison.Ordinal) && trimmed.IndexOf('=', StringComparison.Ordinal) is > 0 and int equals)
            {
                return trimmed[(equals + 1)..].Trim().Trim('"', '\'');
            }
        }

        return null;
    }

    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".mutate", ".venv", "venv", "__pycache__", ".pytest_cache", ".tox", ".nox", "node_modules", ".mypy_cache", ".ruff_cache",
    };

    /// <summary>Copies a folder, leaving out version control, virtual environments, caches and the run's own output.</summary>
    internal static void Copy(string from, string to, string outputDirectory)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        }

        foreach (string directory in Directory.EnumerateDirectories(from))
        {
            string folder = Path.GetFileName(directory);
            if (SkippedFolders.Contains(folder)
                || File.Exists(Path.Combine(directory, "pyvenv.cfg"))
                || string.Equals(Path.GetFullPath(directory), outputDirectory, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Copy(directory, Path.Combine(to, folder), outputDirectory);
        }
    }

    internal static string Resource(string name)
    {
        using Stream stream = typeof(PythonLanguageModule).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The resource {name} is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private MutationBuildResult Failed(MutationBuildRequest request, string root, PhaseTimings timings, params string[] errors) => new()
    {
        ProjectName = Path.GetFileName(root),
        ProjectPath = request.ProjectPath,
        Language = Language,
        Mutants = [],
        Errors = errors,
        Timings = timings,
    };

    private IReadOnlyList<MutatorDescriptor> LoadMutators()
    {
        string output = engine.RunCoreAsync(["list-mutators"], Directory.GetCurrentDirectory(), CancellationToken.None).GetAwaiter().GetResult();
        return
        [
            .. output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => line.Split('\t', 2))
                .Select(parts => new MutatorDescriptor(parts[0], parts[0].Split('.')[0], parts.Length > 1 ? parts[1] : parts[0])),
        ];
    }
}

/// <summary>A syntax error Python found in an instrumented file.</summary>
/// <param name="File">The file, relative to the copy.</param>
/// <param name="Line">1-based line.</param>
/// <param name="Column">1-based column, in characters.</param>
/// <param name="Message">The message.</param>
internal sealed record CompileError(string File, int Line, int Column, string Message)
{
    public override string ToString() => File.Length == 0 ? Message : $"{File}:{Line}:{Column}: {Message}";
}

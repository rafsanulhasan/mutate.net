using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MutateNet.Core;

namespace MutateNet.Go;

/// <summary>A package's test binary.</summary>
/// <param name="ImportPath">The package's import path.</param>
/// <param name="Path">The executable.</param>
/// <param name="Directory">The package's folder in the copy; its tests run there, as <c>go test</c> runs them.</param>
public sealed record GoTestBinary(string ImportPath, string Path, string Directory);

/// <summary>
/// The Go language module. The mutate-go-core engine type-checks the module with go/types and writes every mutant
/// into a copy of it behind <c>__mutateIs(id)</c>, a function it adds to each mutated package; <c>go test -c</c>
/// then builds each package's test binary once. A mutant that does not compile is found from the compiler's
/// positions, left out and marked a compile error, and the build runs again. The artifact is the copy.
/// </summary>
public sealed partial class GoLanguageModule(GoEngine engine) : ILanguageModule
{
    private const int MaxBuilds = 20;
    private IReadOnlyList<MutatorDescriptor>? _mutators;

    /// <summary>The project file name that marks a Go module.</summary>
    public const string ProjectFileName = "go.mod";

    /// <inheritdoc />
    public string Language => "go";

    /// <summary>The engine and go this module runs.</summary>
    public GoEngine Engine => engine;

    /// <summary>The test binaries of the last build, one per package with tests.</summary>
    public IReadOnlyList<GoTestBinary> TestBinaries { get; private set; } = [];

    /// <inheritdoc />
    public IReadOnlyList<MutatorDescriptor> Mutators => _mutators ??= LoadMutators();

    /// <summary>True when <paramref name="projectPath"/> names a go.mod.</summary>
    public static bool IsProject(string projectPath) =>
        string.Equals(Path.GetFileName(projectPath), ProjectFileName, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public async Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string manifest = Path.GetFullPath(IsProject(request.ProjectPath) ? request.ProjectPath : Path.Combine(request.ProjectPath, ProjectFileName));
        string root = Path.GetDirectoryName(manifest)!;
        var timings = new PhaseTimings();
        string work = Path.Combine(Path.GetFullPath(request.OutputDirectory), "go");
        string sandbox = Path.Combine(work, "src");
        string binaries = Path.Combine(work, "bin");

        using (timings.Measure("copy"))
        {
            if (Directory.Exists(sandbox))
            {
                Directory.Delete(sandbox, recursive: true);
            }

            Copy(root, sandbox, Path.GetFullPath(request.OutputDirectory));
            Directory.CreateDirectory(binaries);
        }

        var skipped = new Dictionary<int, string>();
        List<Mutant> mutants;
        List<(string ImportPath, string Dir)> tested;
        for (int build = 1; ; build++)
        {
            string json;
            long start = Stopwatch.GetTimestamp();
            ResourceUse before = ResourceUse.Now();
            try
            {
                json = await engine.RunCoreAsync(
                    ["instrument", "--root", root, "--out", sandbox, "--go", engine.GoPath, .. GoEngine.FilterArguments(request.Filter), "--skip", string.Join(',', skipped.Keys)],
                    root,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                return Failed(request, root, timings, ex.Message);
            }

            timings.Add(build == 1 ? "analyze" : $"analyze {build}", Stopwatch.GetElapsedTime(start), ResourceUse.Now() - before);
            (mutants, List<string> engineErrors, Dictionary<string, List<(int Id, int Start, int End)>> placed, tested) = Parse(json);
            if (engineErrors.Count > 0)
            {
                return Failed(request, root, timings, [.. engineErrors]);
            }

            List<string> output;
            using (timings.Measure(build == 1 ? "build" : $"build {build}"))
            {
                output = await BuildTestsAsync(tested, sandbox, binaries, cancellationToken).ConfigureAwait(false);
            }

            if (output.Count == 0)
            {
                TestBinaries = [.. tested.Select((p, i) => new GoTestBinary(p.ImportPath, BinaryPath(binaries, i), Path.GetFullPath(Path.Combine(sandbox, p.Dir))))];
                break;
            }

            List<CompilerError> errors = [.. output.SelectMany(ParseErrors)];
            Dictionary<int, string> blamed = Blame(errors, placed, sandbox);
            if (blamed.Count == 0 || build == MaxBuilds)
            {
                return Failed(request, root, timings, ["The mutated module does not compile, and the errors are not in a mutant:", .. output.Take(10)]);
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

        return new MutationBuildResult
        {
            ProjectName = ModuleName(manifest) ?? Path.GetFileName(root),
            ProjectPath = manifest,
            Language = Language,
            Mutants = mutants,
            ArtifactPath = sandbox,
            Timings = timings,
        };
    }

    private static string BinaryPath(string binaries, int index) =>
        Path.Combine(binaries, $"{index}.test{(OperatingSystem.IsWindows() ? ".exe" : "")}");

    /// <summary>Builds each tested package's test binary (in parallel); returns the output of the builds that failed.</summary>
    private async Task<List<string>> BuildTestsAsync(List<(string ImportPath, string Dir)> packages, string sandbox, string binaries, CancellationToken cancellationToken)
    {
        using var gate = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount / 2));
        Task<ProcessResult>[] builds = [.. packages.Select(async (p, i) =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                string package = p.Dir == "." ? "." : "./" + p.Dir;
                return await ProcessRunner.RunAsync(
                    engine.GoPath,
                    ["test", "-c", "-vet=off", "-gcflags=-e", "-o", BinaryPath(binaries, i), package],
                    sandbox,
                    engine.ProcessEnvironment(),
                    null,
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        })];
        ProcessResult[] results = await Task.WhenAll(builds).ConfigureAwait(false);
        return [.. results.Where(r => r.ExitCode != 0).Select(r => (r.Error + r.Output).Trim())];
    }

    /// <summary>Compiler errors (<c>file.go:line:column: message</c>) in go's output.</summary>
    internal static IEnumerable<CompilerError> ParseErrors(string output)
    {
        foreach (Match match in ErrorLine().Matches(output))
        {
            yield return new CompilerError(
                match.Groups["file"].Value,
                int.Parse(match.Groups["line"].Value, System.Globalization.CultureInfo.InvariantCulture),
                int.Parse(match.Groups["column"].Value, System.Globalization.CultureInfo.InvariantCulture),
                match.Groups["message"].Value.Trim());
        }
    }

    /// <summary>The mutants whose code an error points into, with the error.</summary>
    internal static Dictionary<int, string> Blame(
        IReadOnlyList<CompilerError> errors,
        IReadOnlyDictionary<string, List<(int Id, int Start, int End)>> placed,
        string sandbox)
    {
        var blamed = new Dictionary<int, string>();
        var offsets = new Dictionary<string, int[]>(StringComparer.Ordinal);
        foreach (CompilerError error in errors)
        {
            string full = Path.GetFullPath(Path.Combine(sandbox, error.File));
            foreach ((string relative, List<(int Id, int Start, int End)> ranges) in placed)
            {
                string file = Path.GetFullPath(Path.Combine(sandbox, relative));
                if (!string.Equals(full, file, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                {
                    continue;
                }

                if (!offsets.TryGetValue(file, out int[]? lineStarts))
                {
                    offsets[file] = lineStarts = LineStarts(File.Exists(file) ? File.ReadAllBytes(file) : []);
                }

                if (error.Line < 1 || error.Line > lineStarts.Length)
                {
                    continue;
                }

                // go counts columns in bytes, from 1.
                int at = lineStarts[error.Line - 1] + error.Column - 1;
                var inside = ranges.Where(r => r.Start <= at && at < r.End).ToList();
                if (inside.Count > 0)
                {
                    blamed.TryAdd(inside.MinBy(r => r.End - r.Start).Id, $"{error.File}:{error.Line}:{error.Column}: {error.Message}");
                }
            }
        }

        return blamed;
    }

    private static int[] LineStarts(byte[] bytes)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\n')
            {
                starts.Add(i + 1);
            }
        }

        return [.. starts];
    }

    /// <summary>Reads the engine's instrument output.</summary>
    internal static (List<Mutant> Mutants, List<string> Errors, Dictionary<string, List<(int Id, int Start, int End)>> Placed, List<(string ImportPath, string Dir)> Tested) Parse(string json)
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

        List<(string, string)> tested = root.TryGetProperty("packages", out JsonElement packages) && packages.ValueKind == JsonValueKind.Array
            ? [.. packages.EnumerateArray().Where(p => p.GetProperty("hasTests").GetBoolean()).Select(p => (p.GetProperty("importPath").GetString()!, p.GetProperty("dir").GetString()!))]
            : [];
        return (mutants, errors, placed, tested);
    }

    /// <summary>The module path from go.mod.</summary>
    private static string? ModuleName(string manifest)
    {
        foreach (string line in File.ReadLines(manifest, Encoding.UTF8))
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("module ", StringComparison.Ordinal))
            {
                return trimmed["module ".Length..].Trim().Trim('"');
            }
        }

        return null;
    }

    /// <summary>Copies a folder, leaving out version control and the run's own output.</summary>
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
            if (folder is ".git" or ".mutate" || string.Equals(Path.GetFullPath(directory), outputDirectory, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Copy(directory, Path.Combine(to, folder), outputDirectory);
        }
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

    [GeneratedRegex(@"^(?<file>[^\s:#][^:\r\n]*\.go):(?<line>\d+):(?<column>\d+): (?<message>.*)$", RegexOptions.Multiline)]
    private static partial Regex ErrorLine();
}

/// <summary>A compiler error at a file position.</summary>
/// <param name="File">The file as go printed it.</param>
/// <param name="Line">1-based line.</param>
/// <param name="Column">1-based column, in bytes.</param>
/// <param name="Message">The message.</param>
internal sealed record CompilerError(string File, int Line, int Column, string Message);

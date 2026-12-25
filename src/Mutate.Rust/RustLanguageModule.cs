using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using MutateNet.Core;

namespace MutateNet.Rust;

/// <summary>
/// The Rust language module. The mutate-rust-core engine parses the sources with syn and writes every mutant into a
/// copy of the package behind <c>crate::__mutate::is(id)</c>; cargo then builds the tests once. A mutant that does
/// not compile (an operator the type lacks, a default value the type cannot build) is found from the compiler's
/// error spans, left out and marked a compile error, and the build runs again. The artifact is the copy.
/// </summary>
public sealed partial class RustLanguageModule(RustEngine engine) : ILanguageModule
{
    private const int MaxBuilds = 10;
    private IReadOnlyList<MutatorDescriptor>? _mutators;

    /// <summary>The project file name that marks a Rust package.</summary>
    public const string ProjectFileName = "Cargo.toml";

    /// <inheritdoc />
    public string Language => "rust";

    /// <summary>The engine and cargo this module runs.</summary>
    public RustEngine Engine => engine;

    /// <summary>The test binaries of the last build.</summary>
    public IReadOnlyList<TestBinary> TestBinaries { get; private set; } = [];

    /// <summary>Where the package's copy is, inside the workspace copy; tests run there.</summary>
    public string? PackageDirectory { get; private set; }

    /// <inheritdoc />
    public IReadOnlyList<MutatorDescriptor> Mutators => _mutators ??= LoadMutators();

    /// <summary>True when <paramref name="projectPath"/> names a Cargo.toml.</summary>
    public static bool IsProject(string projectPath) =>
        string.Equals(Path.GetFileName(projectPath), ProjectFileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the caller's environment.</summary>
    internal Func<string, string?> Variable { get; init; } = Environment.GetEnvironmentVariable;

    /// <summary>The environment cargo and the test binaries run with: their own target folder, and no lint can fail the mutated build.</summary>
    internal static Dictionary<string, string?> CargoEnvironment(string targetDirectory, string? rustFlags) => new()
    {
        ["CARGO_TARGET_DIR"] = targetDirectory,
        ["RUSTFLAGS"] = $"{rustFlags} --cap-lints=allow".Trim(),
        ["CARGO_TERM_COLOR"] = "never",
        ["MUTATE_ACTIVE"] = null,
        ["MUTATE_COVERAGE"] = null,
    };

    /// <inheritdoc />
    public async Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string manifest = Path.GetFullPath(IsProject(request.ProjectPath) ? request.ProjectPath : Path.Combine(request.ProjectPath, ProjectFileName));
        string root = Path.GetDirectoryName(manifest)!;
        var timings = new PhaseTimings();
        string work = Path.Combine(Path.GetFullPath(request.OutputDirectory), "rust");
        string sandbox = Path.Combine(work, "src");
        string target = Path.Combine(work, "target");
        Dictionary<string, string?> environment = CargoEnvironment(target, Variable("RUSTFLAGS"));

        // The package and its crate roots.
        string name;
        string workspace;
        List<string> crateRoots;
        using (timings.Measure("metadata"))
        {
            ProcessResult metadata = await ProcessRunner.RunAsync(engine.CargoPath, ["metadata", "--no-deps", "--format-version", "1", "--manifest-path", manifest], root, environment, null, cancellationToken).ConfigureAwait(false);
            if (metadata.ExitCode != 0)
            {
                return Failed(request, root, timings, $"cargo metadata failed: {metadata.Error.Trim()}");
            }

            try
            {
                (name, workspace, crateRoots) = CargoOutput.ParseMetadata(metadata.Output, manifest);
            }
            catch (InvalidOperationException ex)
            {
                return Failed(request, root, timings, ex.Message);
            }
        }

        // A copy of the whole workspace, so path dependencies and inherited settings still resolve.
        string package = Path.GetFullPath(Path.Combine(sandbox, Path.GetRelativePath(workspace, root)));
        using (timings.Measure("copy"))
        {
            CopyWorkspace(workspace, sandbox, Path.GetFullPath(request.OutputDirectory));
        }

        string[] rootArguments = [.. crateRoots.SelectMany(r => new[] { "--crate-root", Path.GetRelativePath(root, r).Replace('\\', '/') })];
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
                    ["instrument", "--root", root, "--out", package, .. rootArguments, .. RustEngine.FilterArguments(request.Filter), "--skip", string.Join(',', skipped.Keys)],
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

            ProcessResult compiled;
            using (timings.Measure(build == 1 ? "build" : $"build {build}"))
            {
                compiled = await ProcessRunner.RunAsync(
                    engine.CargoPath,
                    ["test", "--no-run", "--message-format=json", "--manifest-path", Path.Combine(package, ProjectFileName)],
                    package,
                    environment,
                    null,
                    cancellationToken).ConfigureAwait(false);
            }

            (List<TestBinary> binaries, List<CompilerError> errors) = CargoOutput.ParseBuild(compiled.Output, Path.Combine(package, ProjectFileName));
            if (compiled.ExitCode == 0)
            {
                TestBinaries = binaries;
                PackageDirectory = package;
                break;
            }

            Dictionary<int, string> blamed = Blame(errors, placed, package, sandbox);
            if (blamed.Count == 0 || build == MaxBuilds)
            {
                string[] messages = errors.Count > 0 ? [.. errors.Select(e => e.Message)] : [compiled.Error.Trim()];
                return Failed(request, root, timings, [$"The mutated {name} does not compile, and the errors are not in a mutant:", .. messages.Take(10)]);
            }

            foreach ((int id, string message) in blamed)
            {
                skipped[id] = message;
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
            ProjectName = name,
            ProjectPath = manifest,
            Language = Language,
            Mutants = mutants,
            ArtifactPath = package,
            Timings = timings,
        };
    }

    /// <summary>The mutants whose code an error points into, with the error's first line.</summary>
    internal static Dictionary<int, string> Blame(
        IReadOnlyList<CompilerError> errors,
        IReadOnlyDictionary<string, List<(int Id, int Start, int End)>> placed,
        string package,
        string workspace)
    {
        var blamed = new Dictionary<int, string>();
        foreach (CompilerError error in errors)
        {
            string summary = error.Message.Split('\n')[0].Trim();
            foreach ((string file, int start, int end) in error.Spans)
            {
                string full = Path.GetFullPath(Path.Combine(workspace, file));
                foreach ((string relative, List<(int Id, int Start, int End)> ranges) in placed)
                {
                    if (!CargoOutput.SamePath(full, Path.Combine(package, relative)))
                    {
                        continue;
                    }

                    // The innermost mutant code the error falls in; an error that spans a whole site blames all of it.
                    var inside = ranges.Where(r => r.Start <= start && end <= r.End).ToList();
                    IEnumerable<(int Id, int Start, int End)> culprits = inside.Count > 0
                        ? [inside.MinBy(r => r.End - r.Start)]
                        : ranges.Where(r => start <= r.Start && r.End <= end);
                    foreach ((int id, _, _) in culprits)
                    {
                        blamed.TryAdd(id, summary);
                    }
                }
            }
        }

        return blamed;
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

    /// <summary>Makes a fresh copy of a workspace. Dependencies on folders outside it keep pointing there.</summary>
    internal static void CopyWorkspace(string workspace, string to, string outputDirectory)
    {
        if (Directory.Exists(to))
        {
            Directory.Delete(to, recursive: true);
        }

        Copy(workspace, to, outputDirectory);
        foreach (string copied in Directory.EnumerateFiles(to, ProjectFileName, SearchOption.AllDirectories))
        {
            OutsidePaths.MakeAbsolute(copied, Path.Combine(workspace, Path.GetRelativePath(to, copied)), workspace, DependencyFolder());
        }
    }

    /// <summary>Copies a folder, leaving out build output, version control and the run's own output.</summary>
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
            if (folder is "target" or ".git" or ".mutate" || CargoOutput.SamePath(directory, outputDirectory))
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
        string output = engine.RunCoreAsync(["list-mutators"], CancellationToken.None).GetAwaiter().GetResult();
        return
        [
            .. output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => line.Split('\t', 2))
                .Select(parts => new MutatorDescriptor(parts[0], parts[0].Split('.')[0], parts.Length > 1 ? parts[1] : parts[0])),
        ];
    }

    /// <summary>The folder in <c>shared = { path = "../shared" }</c>.</summary>
    [GeneratedRegex(@"\bpath\s*=\s*[""'](?<path>\.\.?[/\\][^""']*)")]
    internal static partial Regex DependencyFolder();
}

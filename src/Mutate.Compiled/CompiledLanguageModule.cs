using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.Compiled;

/// <summary>
/// Mutates compiled code. The engine reads its debug information to find the instructions that
/// an operator in the project's sources was compiled to, and writes what its test run needs: copies of the
/// WebAssembly modules that hold every mutant behind a switch, or a list of the changes to a program. Nothing is
/// compiled again, except for LLVM IR, where the engine runs the project's build once. Mutants are reported at their
/// place in the source. The artifact is the folder with those files.
/// </summary>
/// <param name="engine">The engine.</param>
/// <param name="modules">The files to mutate; for <see cref="CompiledKind.Llvm"/>, the build command.</param>
/// <param name="programs">For <see cref="CompiledKind.Llvm"/>: globs of the programs with the tests; empty when the engine finds them.</param>
public sealed class CompiledLanguageModule(CompiledEngine engine, IReadOnlyList<string> modules, IReadOnlyList<string>? programs = null) : ILanguageModule
{
    private IReadOnlyList<MutatorDescriptor>? _mutators;

    /// <inheritdoc />
    public string Language => engine.Kind.Component;

    /// <summary>The engine this module runs.</summary>
    public CompiledEngine Engine => engine;

    /// <summary>The modules or programs to mutate. Those of an LLVM build are known after <see cref="BuildAsync"/>.</summary>
    public IReadOnlyList<string> Modules { get; private set; } = engine.Kind == CompiledKind.Llvm ? [] : modules;

    /// <summary>What the engine wrote for each of them, in the order of <see cref="Modules"/>.</summary>
    public IReadOnlyList<string> MutatedModules { get; private set; } = [];

    /// <inheritdoc />
    public IReadOnlyList<MutatorDescriptor> Mutators => _mutators ??= LoadMutators();

    /// <inheritdoc />
    /// <remarks>The folder of <see cref="MutationBuildRequest.ProjectPath"/> holds the sources; the file need not exist.</remarks>
    public async Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string project = Path.GetFullPath(request.ProjectPath);
        string root = Path.GetDirectoryName(project)!;
        string[] input = engine.Kind == CompiledKind.Llvm
            ? [.. modules.SelectMany(m => new[] { "--build", m }), .. (programs ?? []).SelectMany(p => new[] { "--program", p })]
            : [.. modules.SelectMany(m => new[] { "--module", m })];
        string output = Path.Combine(Path.GetFullPath(request.OutputDirectory), Language);
        var timings = new PhaseTimings();
        List<Mutant> mutants = [];
        string[] warnings = [];
        string[] errors = [];
        try
        {
            using (timings.Measure("instrument"))
            {
                string json = await engine.RunCoreAsync(
                    ["instrument", "--root", root, "--out", output, .. input, .. FilterArguments(request.Filter)],
                    cancellationToken).ConfigureAwait(false);
                (mutants, MutatedModules, string[]? built, warnings) = Parse(json);
                Modules = built ?? Modules;
            }

            if (mutants.Count == 0 && warnings.Length > 0)
            {
                (errors, warnings) = (warnings, []); // they say why there is nothing to test
            }
        }
        catch (InvalidOperationException ex)
        {
            errors = [ex.Message];
        }

        return new MutationBuildResult
        {
            ProjectName = Path.GetFileName(root),
            ProjectPath = project,
            Language = Language,
            Mutants = mutants,
            ArtifactPath = errors.Length == 0 ? output : null,
            Errors = errors,
            Warnings = warnings,
            Timings = timings,
        };
    }

    /// <summary>The engine arguments that select files and mutators.</summary>
    internal static IEnumerable<string> FilterArguments(MutationFilter filter) =>
    [
        .. filter.IncludeFiles.SelectMany(glob => new[] { "--mutate", glob }),
        .. filter.ExcludeFiles.SelectMany(glob => new[] { "--mutate", "!" + glob }),
        .. filter.ExcludeMutators.SelectMany(id => new[] { "--exclude-mutator", id }),
    ];

    /// <summary>Reads the engine's instrument output.</summary>
    internal static (List<Mutant> Mutants, string[] Modules, string[]? Programs, string[] Warnings) Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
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

        return (mutants, Strings(root.GetProperty("modules")), root.TryGetProperty("programs", out JsonElement built) ? Strings(built) : null, Strings(root.GetProperty("warnings")));
    }

    private static string[] Strings(JsonElement array) => [.. array.EnumerateArray().Select(x => x.GetString()!)];

    private IReadOnlyList<MutatorDescriptor> LoadMutators()
    {
        string output = engine.RunCoreAsync(["list-mutators"], CancellationToken.None).GetAwaiter().GetResult();
        return
        [
            .. output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => line.Split('\t', 2))
                .Select(parts => new MutatorDescriptor(parts[0], parts[0][..parts[0].LastIndexOf('.')], parts[1])),
        ];
    }
}

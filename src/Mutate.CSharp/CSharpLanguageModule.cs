using MutateNet.Core;
using MutateNet.CSharp.Il;
using MutateNet.CSharp.Loading;

namespace MutateNet.CSharp;

/// <summary>The C# language module: load with MSBuildWorkspace, mutate with Roslyn, emit one assembly.</summary>
public sealed class CSharpLanguageModule : ILanguageModule
{
    /// <inheritdoc />
    public string Language => "csharp";

    /// <inheritdoc />
    public IReadOnlyList<MutatorDescriptor> Mutators => MutationEngine.Mutators;

    /// <summary>MSBuild global properties for the design-time build (Configuration, TargetFramework, ...).</summary>
    public IReadOnlyDictionary<string, string>? MSBuildProperties { get; init; }

    /// <summary>Reuse cached compiler inputs instead of running an MSBuild design-time build when they are still valid.</summary>
    public bool UseInputsCache { get; init; } = true;

    /// <summary>A workspace shared by every project this module loads (a solution run); null loads each on its own.</summary>
    public ProjectLoadSession? Session { get; init; }

    /// <summary>Which code is also (or only, with <see cref="IlMutationMode.All"/>) mutated in IL.</summary>
    public IlMutationMode IlMutation { get; init; } = IlMutationMode.Off;

    /// <inheritdoc />
    public async Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        MutationBuildResult result = await BuildOnceAsync(request, UseInputsCache, cancellationToken).ConfigureAwait(false);
        if (result.Errors.Count > 0 && result.LoadedFromCache)
        {
            // The cache may be missing something a full load would see (a generator that started producing
            // code, say): drop it and load through MSBuild once more before reporting a failure.
            ProjectLoader.InvalidateCache(request.ProjectPath);
            result = await BuildOnceAsync(request, useCache: false, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private async Task<MutationBuildResult> BuildOnceAsync(MutationBuildRequest request, bool useCache, CancellationToken cancellationToken)
    {
        var timings = new PhaseTimings();
        long loadStart = System.Diagnostics.Stopwatch.GetTimestamp();
        ResourceUse loadBefore = ResourceUse.Now();
        LoadedProject project = await ProjectLoader.LoadAsync(request.ProjectPath, MSBuildProperties, useCache, Session, cancellationToken).ConfigureAwait(false);
        timings.Add(project.FromCache ? "load (cache)" : "load (msbuild)", System.Diagnostics.Stopwatch.GetElapsedTime(loadStart), ResourceUse.Now() - loadBefore);

        CSharpMutationResult mutation = MutationEngine.Mutate(
            project.Compilation,
            new CSharpMutationOptions
            {
                ProjectDirectory = Path.GetDirectoryName(project.ProjectPath),
                Filter = request.Filter,
                FirstMutantId = request.FirstMutantId,
                IlMutation = IlMutation,
                GeneratorOutput = project.GeneratorOutput,
            },
            timings,
            cancellationToken);

        var errors = new List<string>();
        string? artifactPath = null;
        using (timings.Measure("emit"))
        {
            Directory.CreateDirectory(request.OutputDirectory);
            string assemblyPath = Path.Combine(request.OutputDirectory, project.AssemblyName + ".dll");
            await using FileStream pe = File.Create(assemblyPath);
            await using FileStream pdb = File.Create(Path.ChangeExtension(assemblyPath, ".pdb"));
            CSharpEmitOutcome outcome = MutationEngine.Emit(mutation, pe, pdb, cancellationToken);
            if (outcome.Success)
            {
                artifactPath = assemblyPath;
            }
            else
            {
                errors.AddRange(outcome.Errors.Select(d => d.ToString()));
            }
        }

        return new MutationBuildResult
        {
            ProjectName = project.Name,
            ProjectPath = project.ProjectPath,
            Language = Language,
            Mutants = mutation.Mutants,
            EquivalentMutants = mutation.EquivalentMutants,
            ArtifactPath = artifactPath,
            Errors = errors,
            Warnings = mutation.Warnings,
            SourceTexts = mutation.SourceTexts,
            Timings = timings,
            LoadedFromCache = project.FromCache,
        };
    }
}

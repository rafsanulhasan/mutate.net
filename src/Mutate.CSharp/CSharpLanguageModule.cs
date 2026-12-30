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
        await OffContext.Leave();
        MutationBuildResult result = await BuildOnceAsync(request, cancellationToken);
        if (result.Errors.Count > 0 && result.LoadedFromCache)
        {
            // The cache may be missing something a full load would see (a generator that started producing
            // code, say): drop it and load through MSBuild once more before reporting a failure.
            ProjectLoader.InvalidateCache(request.ProjectPath);
            result = await BuildOnceAsync(request, cancellationToken);
        }

        return result;
    }

    private async Task<MutationBuildResult> BuildOnceAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        var timings = new PhaseTimings();
        long loadStart = System.Diagnostics.Stopwatch.GetTimestamp();
        ResourceUse loadBefore = ResourceUse.Now();
        LoadedProject project = await ProjectLoader.LoadAsync(request.ProjectPath, MSBuildProperties, UseInputsCache, Session, request.Frameworks, cancellationToken);
        project = project with { Compilation = BuiltVersion.Apply(project.Compilation, project.OutputPath) };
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
            using FileStream pe = File.Create(assemblyPath);
            using FileStream pdb = File.Create(Path.ChangeExtension(assemblyPath, ".pdb"));
            CSharpEmitOutcome outcome = MutationEngine.EmitWith(EmbeddedResources.Read(project.OutputPath), mutation, pe, pdb, cancellationToken);
            if (outcome.Success)
            {
                artifactPath = assemblyPath;
            }
            else
            {
                errors.AddRange(outcome.Errors.Select(d => d.ToString()));
            }
        }

        List<Mutant> mutants = [.. mutation.Mutants];
        List<string> warnings = [.. mutation.Warnings];
        IAssemblyVariants? variants = null;
        // The original assembly, as the tests were built with it.
        if (artifactPath is not null && request.ArchitectureTestApplications
            .Select(t => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(t))!, project.AssemblyName + ".dll")).FirstOrDefault(File.Exists) is { } original)
        {
            using (timings.Measure("architecture"))
            {
                try
                {
                    (List<Mutant> found, variants) = Architecture.ArchitectureEngine.Generate(
                        project.Compilation,
                        original,
                        request.ArchitectureTestApplications,
                        new FileFilter(Path.GetDirectoryName(project.ProjectPath), request.Filter),
                        MutateNet.CSharp.Mutators.MutatorSelection.For(request.Filter),
                        mutation.LeftOut,
                        mutants.Count == 0 ? request.FirstMutantId : mutants.Max(m => m.Id) + 1,
                        cancellationToken);
                    mutants.AddRange(found);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    warnings.Add($"No architecture mutants for {project.Name}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        return new MutationBuildResult
        {
            ProjectName = project.Name,
            ProjectPath = project.ProjectPath,
            Language = Language,
            Mutants = mutants,
            Variants = variants,
            EquivalentMutants = mutation.EquivalentMutants,
            ArtifactPath = artifactPath,
            Errors = errors,
            Warnings = warnings,
            SourceTexts = mutation.SourceTexts,
            Exclusions = mutation.Exclusions,
            ExclusionProblems = mutation.ExclusionProblems,
            Timings = timings,
            LoadedFromCache = project.FromCache,
            TargetFramework = project.TargetFramework,
            OtherTargetFrameworks = [.. project.TargetFrameworks.Where(f => f != project.TargetFramework)],
        };
    }
}

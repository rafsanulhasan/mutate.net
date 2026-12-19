using MutateNet.Core;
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

    /// <inheritdoc />
    public async Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var timings = new PhaseTimings();

        LoadedProject project;
        using (timings.Measure("load"))
        {
            project = await ProjectLoader.LoadAsync(request.ProjectPath, MSBuildProperties, cancellationToken).ConfigureAwait(false);
        }

        CSharpMutationResult mutation = MutationEngine.Mutate(
            project.Compilation,
            new CSharpMutationOptions { ProjectDirectory = Path.GetDirectoryName(project.ProjectPath), Filter = request.Filter },
            timings,
            cancellationToken);

        var errors = mutation.UnresolvedErrors.Select(d => d.ToString()).ToList();
        string? artifactPath = null;
        if (errors.Count == 0)
        {
            using (timings.Measure("emit"))
            {
                Directory.CreateDirectory(request.OutputDirectory);
                string assemblyPath = Path.Combine(request.OutputDirectory, project.AssemblyName + ".dll");
                string pdbPath = Path.ChangeExtension(assemblyPath, ".pdb");
                await using (FileStream pe = File.Create(assemblyPath))
                await using (FileStream pdb = File.Create(pdbPath))
                {
                    var emit = MutationEngine.Emit(mutation.Compilation, pe, pdb, cancellationToken);
                    if (emit.Success)
                    {
                        artifactPath = assemblyPath;
                    }
                    else
                    {
                        errors.AddRange(emit.Diagnostics
                            .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
                            .Select(d => d.ToString()));
                    }
                }
            }
        }

        return new MutationBuildResult
        {
            ProjectName = project.Name,
            ProjectPath = project.ProjectPath,
            Language = Language,
            Mutants = mutation.Mutants,
            ArtifactPath = artifactPath,
            Errors = errors,
            Timings = timings,
        };
    }
}

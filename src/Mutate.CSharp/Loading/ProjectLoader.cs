using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.MSBuild;

namespace MutateNet.CSharp.Loading;

/// <summary>A loaded project: its compiler inputs as Roslyn sees them.</summary>
public sealed record LoadedProject(string Name, string ProjectPath, string AssemblyName, string? OutputPath, CSharpCompilation Compilation, IReadOnlyList<string> Warnings);

/// <summary>
/// Opens a project through MSBuildWorkspace, which runs a design-time build in a separate build host and
/// returns the real compiler inputs: references, defines, analyzers and source-generator output.
/// </summary>
public static class ProjectLoader
{
    /// <summary>Loads one C# project.</summary>
    public static async Task<LoadedProject> LoadAsync(string projectPath, IReadOnlyDictionary<string, string>? properties, CancellationToken cancellationToken)
    {
        string fullPath = Path.GetFullPath(projectPath);
        var msbuildProperties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Design-time build only: do not compile, and do not let analyzers slow the load down.
            ["DesignTimeBuild"] = "true",
            ["RunAnalyzers"] = "false",
        };
        if (properties is not null)
        {
            foreach (var (key, value) in properties)
            {
                msbuildProperties[key] = value;
            }
        }

        using MSBuildWorkspace workspace = MSBuildWorkspace.Create(msbuildProperties);
        var warnings = new List<string>();
        using var _ = workspace.RegisterWorkspaceFailedHandler(e =>
        {
            lock (warnings)
            {
                warnings.Add($"{e.Diagnostic.Kind}: {e.Diagnostic.Message}");
            }
        });

        Project project = await workspace.OpenProjectAsync(fullPath, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (project.Language != LanguageNames.CSharp)
        {
            throw new NotSupportedException($"{project.Name} is a {project.Language} project; only C# is supported.");
        }

        Compilation compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Roslyn returned no compilation for {project.Name}.");

        return new LoadedProject(
            project.Name,
            fullPath,
            project.AssemblyName,
            project.OutputFilePath,
            (CSharpCompilation)compilation,
            warnings);
    }
}

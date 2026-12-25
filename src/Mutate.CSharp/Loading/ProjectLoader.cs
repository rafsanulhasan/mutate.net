using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.MSBuild;
using MutateNet.Core;

namespace MutateNet.CSharp.Loading;

/// <summary>A loaded project: its compiler inputs as Roslyn sees them.</summary>
public sealed record LoadedProject(string Name, string ProjectPath, string AssemblyName, string? OutputPath, CSharpCompilation Compilation, IReadOnlyList<string> Warnings)
{
    /// <summary>True when the compilation was rebuilt from cached inputs instead of an MSBuild load.</summary>
    public bool FromCache { get; init; }

    /// <summary>The target framework it was loaded for, when the project has several.</summary>
    public string? TargetFramework { get; init; }

    /// <summary>Every target framework of the project when it has several; empty for one.</summary>
    public IReadOnlyList<string> TargetFrameworks { get; init; } = [];

    /// <summary>The paths of the syntax trees that source generators produced (as in the compilation).</summary>
    public IReadOnlySet<string> GeneratorOutput { get; init; } = new HashSet<string>();
}

/// <summary>
/// Loads a project's compilation. The first run opens it through MSBuildWorkspace, which runs a design-time
/// build in a separate build host and returns the real compiler inputs (references, defines, analyzers,
/// source-generator output); those inputs are then cached, and later runs rebuild the compilation from
/// them directly, skipping MSBuild, until something that could change them changes.
/// </summary>
public static class ProjectLoader
{
    /// <summary>Loads one C# project, from the inputs cache when it is valid.</summary>
    public static Task<LoadedProject> LoadAsync(string projectPath, IReadOnlyDictionary<string, string>? properties, bool useCache, CancellationToken cancellationToken) =>
        LoadAsync(projectPath, properties, useCache, session: null, cancellationToken);

    /// <summary>Loads one C# project for the target framework that <see cref="FrameworkSelection.Default"/> picks.</summary>
    public static Task<LoadedProject> LoadAsync(string projectPath, IReadOnlyDictionary<string, string>? properties, bool useCache, ProjectLoadSession? session, CancellationToken cancellationToken) =>
        LoadAsync(projectPath, properties, useCache, session, FrameworkSelection.Default, cancellationToken);

    /// <summary>
    /// Loads one C# project, from the inputs cache when it is valid. With a <paramref name="session"/>, an MSBuild
    /// load goes through the session's workspace, so loading several projects of a solution starts the build host
    /// once and reuses projects already loaded as references. Of several target frameworks, <paramref name="selection"/> picks one.
    /// </summary>
    public static async Task<LoadedProject> LoadAsync(string projectPath, IReadOnlyDictionary<string, string>? properties, bool useCache, ProjectLoadSession? session, FrameworkSelection selection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);
        string fullPath = Path.GetFullPath(projectPath);
        string fingerprint = InputsCache.Fingerprint(fullPath, properties);
        string sourceSet = InputsCache.SourceSetHash(fullPath);
        if (useCache && await InputsCache.TryReadAsync(fullPath, fingerprint, sourceSet, selection, cancellationToken).ConfigureAwait(false) is { } cached)
        {
            CSharpCompilation rebuilt = InputsCache.Rebuild(cached, cancellationToken);
            var written = new HashSet<string>(cached.Sources, StringComparer.Ordinal);
            return new LoadedProject(cached.ProjectName, fullPath, cached.AssemblyName, cached.OutputPath, rebuilt, [])
            {
                FromCache = true,
                TargetFramework = cached.TargetFramework,
                TargetFrameworks = cached.TargetFrameworks,
                GeneratorOutput = rebuilt.SyntaxTrees.Select(t => t.FilePath).Where(p => !written.Contains(p)).ToHashSet(StringComparer.Ordinal),
            };
        }

        return await LoadWithMSBuildAsync(fullPath, properties, fingerprint, sourceSet, session, selection, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Forgets the cached inputs of a project.</summary>
    public static void InvalidateCache(string projectPath) => InputsCache.Delete(Path.GetFullPath(projectPath));

    internal static MSBuildWorkspace CreateWorkspace(IReadOnlyDictionary<string, string>? properties)
    {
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

        return MSBuildWorkspace.Create(msbuildProperties);
    }

    private static async Task<LoadedProject> LoadWithMSBuildAsync(string fullPath, IReadOnlyDictionary<string, string>? properties, string fingerprint, string sourceSet, ProjectLoadSession? session, FrameworkSelection selection, CancellationToken cancellationToken)
    {
        using MSBuildWorkspace? owned = session is null ? CreateWorkspace(properties) : null;
        MSBuildWorkspace workspace = owned ?? session!.Workspace(properties);
        var warnings = new List<string>();
        using var _ = workspace.RegisterWorkspaceFailedHandler(e =>
        {
            lock (warnings)
            {
                warnings.Add($"{e.Diagnostic.Kind}: {e.Diagnostic.Message}");
            }
        });

        // A project an earlier load brought in as a reference is in the workspace already.
        Project project = workspace.CurrentSolution.Projects.FirstOrDefault(p => string.Equals(p.FilePath, fullPath, StringComparison.OrdinalIgnoreCase))
            ?? await workspace.OpenProjectAsync(fullPath, cancellationToken: cancellationToken).ConfigureAwait(false);

        // With several target frameworks the workspace holds the project once for each, named "Shop(net11.0)", and gives the first.
        Project[] builds = [.. project.Solution.Projects.Where(p => string.Equals(p.FilePath, fullPath, StringComparison.OrdinalIgnoreCase))];
        string[] frameworks = [.. builds.Select(FrameworkOf).OfType<string>()];
        string? framework = null;
        if (builds.Length > 1 && frameworks.Length == builds.Length)
        {
            framework = selection.Pick(project.AssemblyName, frameworks);
            project = builds[Array.IndexOf(frameworks, framework)];
        }
        else
        {
            frameworks = [];
        }

        return await CompileAsync(project, fullPath, fingerprint, sourceSet, frameworks, framework, warnings, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The project's name without the target framework that the workspace adds.</summary>
    internal static string NameOf(Project project) =>
        FrameworkOf(project) is { } framework ? project.Name[..^(framework.Length + 2)] : project.Name;

    private static string? FrameworkOf(Project project) =>
        project.Name.EndsWith(')') && project.Name.LastIndexOf('(') is > 0 and int open && TargetFramework.TryParse(project.Name[(open + 1)..^1], out _)
            ? project.Name[(open + 1)..^1]
            : null;

    private static async Task<LoadedProject> CompileAsync(Project project, string fullPath, string fingerprint, string sourceSet, string[] frameworks, string? framework, List<string> warnings, CancellationToken cancellationToken)
    {
        if (project.Language != LanguageNames.CSharp)
        {
            throw new NotSupportedException($"{project.Name} is a {project.Language} project; only C# is supported.");
        }

        var compilation = (CSharpCompilation)(await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false))!;
        try
        {
            CompilationInputs inputs = await InputsCache.CaptureAsync(project, fingerprint, sourceSet, cancellationToken).ConfigureAwait(false);
            inputs.TargetFrameworks = [.. frameworks];
            inputs.TargetFramework = framework;
            await InputsCache.WriteAsync(fullPath, inputs, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException exception)
        {
            warnings.Add($"Could not save the project inputs cache: {exception.Message}");
        }
        catch (UnauthorizedAccessException exception)
        {
            warnings.Add($"Could not save the project inputs cache: {exception.Message}");
        }

        var generatorOutput = new HashSet<string>(StringComparer.Ordinal);
        foreach (SourceGeneratedDocument generated in await project.GetSourceGeneratedDocumentsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (generated.FilePath is { } path)
            {
                generatorOutput.Add(path);
            }
        }

        return new LoadedProject(
            NameOf(project),
            fullPath,
            project.AssemblyName,
            project.OutputFilePath,
            compilation,
            warnings)
        {
            GeneratorOutput = generatorOutput,
            TargetFramework = framework,
            TargetFrameworks = frameworks,
        };
    }
}

/// <summary>
/// One MSBuildWorkspace for every project a run loads, created on first use: a solution run starts the build host
/// once instead of once per project. Projects are loaded one after another; the workspace is not shared across threads.
/// </summary>
public sealed class ProjectLoadSession : IDisposable
{
    private MSBuildWorkspace? _workspace;

    internal MSBuildWorkspace Workspace(IReadOnlyDictionary<string, string>? properties) =>
        _workspace ??= ProjectLoader.CreateWorkspace(properties);

    /// <inheritdoc />
    public void Dispose() => _workspace?.Dispose();
}

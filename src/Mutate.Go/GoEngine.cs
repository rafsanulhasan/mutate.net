using MutateNet.Core;

namespace MutateNet.Go;

/// <summary>The tools a Go run needs: the mutate-go-core engine and the go command.</summary>
/// <param name="CorePath">The mutate-go-core binary.</param>
/// <param name="GoPath">The go command.</param>
public sealed record GoEngine(string CorePath, string GoPath)
{
    /// <summary>Points at a mutate-go-core binary to use instead of the one shipped with the tool.</summary>
    public const string CoreVariable = "MUTATE_GO_CORE";

    /// <summary>Finds the engine (the shipped copy, then a build in the repository) and go.</summary>
    public static GoEngine Locate() => Locate(Environment.GetEnvironmentVariable, AppContext.BaseDirectory, UsualPlaces());

    /// <summary><see cref="Locate()"/> with the given environment, tool folder and places to look for go off the PATH.</summary>
    internal static GoEngine Locate(Func<string, string?> variable, string toolDirectory, IEnumerable<string> usualPlaces)
    {
        string core = LocateCore(variable(CoreVariable), toolDirectory)
            ?? throw new InvalidOperationException("The Go engine (mutate-go-core) was not found. Build go/mutate-go-core, or set MUTATE_GO_CORE.");
        string go = LocateGo(variable, usualPlaces)
            ?? throw new InvalidOperationException("go was not found. Install Go from https://go.dev/dl, or put it on the PATH.");
        return new GoEngine(core, go);
    }

    private static string? LocateCore(string? configured, string toolDirectory)
    {
        if (configured is { Length: > 0 })
        {
            return File.Exists(configured)
                ? Path.GetFullPath(configured)
                : throw new InvalidOperationException($"{CoreVariable} points to {configured}, which does not exist.");
        }

        string name = Platform.Executable("mutate-go-core", OperatingSystem.IsWindows());
        string? bundled = NativeBinaries.Bundled("go", name, toolDirectory);
        if (bundled is not null)
        {
            return bundled;
        }

        for (DirectoryInfo? directory = new(toolDirectory); directory is not null; directory = directory.Parent)
        {
            string built = Path.Combine(directory.FullName, "go", "mutate-go-core", name);
            if (File.Exists(built))
            {
                return built;
            }
        }

        return null;
    }

    private static string? LocateGo(Func<string, string?> variable, IEnumerable<string> usualPlaces)
    {
        string name = Platform.Executable("go", OperatingSystem.IsWindows());
        string[] folders = variable("PATH")?.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) ?? [];
        IEnumerable<string> onPath = folders.Select(folder => Path.Combine(folder.Trim('"'), name));
        string? inRoot = variable("GOROOT") is { Length: > 0 } root ? Path.Combine(root, "bin", name) : null;
        return onPath.Append(inRoot).Concat(usualPlaces).FirstOrDefault(File.Exists);
    }

    /// <summary>Where Go's installers put it.</summary>
    internal static IReadOnlyList<string> UsualPlaces() =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Go", "bin", "go.exe"),
        "/usr/local/go/bin/go",
        "/opt/homebrew/bin/go",
    ];

    /// <summary>The engine arguments that select files and mutators.</summary>
    internal static IEnumerable<string> FilterArguments(MutationFilter filter)
    {
        foreach (string glob in filter.IncludeFiles)
        {
            yield return "--mutate";
            yield return glob;
        }

        foreach (string glob in filter.ExcludeFiles)
        {
            yield return "--mutate";
            yield return "!" + glob;
        }

        foreach (string mutator in filter.ExcludeMutators)
        {
            yield return "--exclude-mutator";
            yield return mutator;
        }
    }

    /// <summary>The environment go and the test binaries run with.</summary>
    internal Dictionary<string, string?> ProcessEnvironment()
    {
        var environment = new Dictionary<string, string?>
        {
            ["GOWORK"] = "off",
            ["MUTATE_ACTIVE"] = null,
            ["MUTATE_COVERAGE"] = null,
            // go must be on the PATH for the engine's go list.
            ["PATH"] = Path.GetDirectoryName(GoPath) + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
        };
        return environment;
    }

    /// <summary>Runs the engine and returns its standard output, or throws with its error output.</summary>
    internal async Task<string> RunCoreAsync(IEnumerable<string> arguments, string workingDirectory, CancellationToken cancellationToken)
    {
        ProcessResult result = await ProcessRunner.RunAsync(CorePath, arguments, workingDirectory, ProcessEnvironment(), null, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0
            ? result.Output
            : throw new InvalidOperationException($"mutate-go-core failed: {result.Error.Trim()}");
    }
}

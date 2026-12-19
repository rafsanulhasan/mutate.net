using System.Runtime.InteropServices;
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
    public static GoEngine Locate()
    {
        string core = LocateCore(Environment.GetEnvironmentVariable(CoreVariable))
            ?? throw new InvalidOperationException("The Go engine (mutate-go-core) was not found. Build go/mutate-go-core, or set MUTATE_GO_CORE.");
        string go = LocateGo()
            ?? throw new InvalidOperationException("go was not found. Install Go from https://go.dev/dl, or put it on the PATH.");
        return new GoEngine(core, go);
    }

    internal static string? LocateCore(string? configured)
    {
        if (configured is { Length: > 0 })
        {
            return File.Exists(configured)
                ? Path.GetFullPath(configured)
                : throw new InvalidOperationException($"{CoreVariable} points to {configured}, which does not exist.");
        }

        string name = OperatingSystem.IsWindows() ? "mutate-go-core.exe" : "mutate-go-core";
        string bundled = Path.Combine(AppContext.BaseDirectory, "go", "native", RuntimeInformation.RuntimeIdentifier, name);
        if (File.Exists(bundled))
        {
            return bundled;
        }

        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string built = Path.Combine(directory.FullName, "go", "mutate-go-core", name);
            if (File.Exists(built))
            {
                return built;
            }
        }

        return null;
    }

    private static string? LocateGo()
    {
        string name = OperatingSystem.IsWindows() ? "go.exe" : "go";
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(directory.Trim('"'), name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        string?[] known =
        [
            Environment.GetEnvironmentVariable("GOROOT") is { Length: > 0 } root ? Path.Combine(root, "bin", name) : null,
            OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Go", "bin", name) : null,
            "/usr/local/go/bin/go",
            "/opt/homebrew/bin/go",
        ];
        return known.FirstOrDefault(File.Exists);
    }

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

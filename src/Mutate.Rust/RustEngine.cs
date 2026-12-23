using MutateNet.Core;

namespace MutateNet.Rust;

/// <summary>The tools a Rust run needs: the mutate-rust-core engine and cargo.</summary>
/// <param name="CorePath">The mutate-rust-core binary.</param>
/// <param name="CargoPath">cargo.</param>
public sealed record RustEngine(string CorePath, string CargoPath)
{
    /// <summary>Points at a mutate-rust-core binary to use instead of the one shipped with the tool.</summary>
    public const string CoreVariable = "MUTATE_RUST_CORE";

    /// <summary>Finds the engine (the shipped copy, then a build in the repository) and cargo.</summary>
    public static RustEngine Locate() =>
        Locate(Environment.GetEnvironmentVariable, AppContext.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary><see cref="Locate()"/> with the given environment, tool folder and home folder.</summary>
    internal static RustEngine Locate(Func<string, string?> variable, string toolDirectory, string home)
    {
        string core = LocateCore(variable(CoreVariable), toolDirectory)
            ?? throw new InvalidOperationException("The Rust engine (mutate-rust-core) was not found. Build rust/mutate-rust-core, or set MUTATE_RUST_CORE.");
        string cargo = LocateCargo(variable, home)
            ?? throw new InvalidOperationException("cargo was not found. Install Rust from https://rustup.rs, or set CARGO to cargo's path.");
        return new RustEngine(core, cargo);
    }

    private static string? LocateCore(string? configured, string toolDirectory)
    {
        if (configured is { Length: > 0 })
        {
            return File.Exists(configured)
                ? Path.GetFullPath(configured)
                : throw new InvalidOperationException($"{CoreVariable} points to {configured}, which does not exist.");
        }

        string name = Platform.Executable("mutate-rust-core", OperatingSystem.IsWindows());
        string? bundled = NativeBinaries.Bundled("rust", name, toolDirectory);
        if (bundled is not null)
        {
            return bundled;
        }

        for (DirectoryInfo? directory = new(toolDirectory); directory is not null; directory = directory.Parent)
        {
            string built = Path.Combine(directory.FullName, "rust", "mutate-rust-core", "target", "release", name);
            if (File.Exists(built))
            {
                return built;
            }
        }

        return null;
    }

    private static string? LocateCargo(Func<string, string?> variable, string home)
    {
        string name = Platform.Executable("cargo", OperatingSystem.IsWindows());
        string[] folders = variable("PATH")?.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) ?? [];
        IEnumerable<string> onPath = folders.Select(folder => Path.Combine(folder.Trim('"'), name));
        string cargoHome = variable("CARGO_HOME") is { Length: > 0 } configured ? configured : Path.Combine(home, ".cargo");
        return onPath.Prepend(variable("CARGO")).Append(Path.Combine(cargoHome, "bin", name)).FirstOrDefault(File.Exists);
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

    /// <summary>Runs the engine and returns its standard output, or throws with its error output.</summary>
    internal async Task<string> RunCoreAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        ProcessResult result = await ProcessRunner.RunAsync(CorePath, arguments, Directory.GetCurrentDirectory(), null, null, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0
            ? result.Output
            : throw new InvalidOperationException($"mutate-rust-core failed: {result.Error.Trim()}");
    }
}

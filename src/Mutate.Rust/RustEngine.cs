using System.Runtime.InteropServices;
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
    public static RustEngine Locate()
    {
        string core = LocateCore(Environment.GetEnvironmentVariable(CoreVariable))
            ?? throw new InvalidOperationException("The Rust engine (mutate-rust-core) was not found. Build rust/mutate-rust-core, or set MUTATE_RUST_CORE.");
        string cargo = LocateCargo()
            ?? throw new InvalidOperationException("cargo was not found. Install Rust from https://rustup.rs, or set CARGO to cargo's path.");
        return new RustEngine(core, cargo);
    }

    internal static string? LocateCore(string? configured)
    {
        if (configured is { Length: > 0 })
        {
            return File.Exists(configured)
                ? Path.GetFullPath(configured)
                : throw new InvalidOperationException($"{CoreVariable} points to {configured}, which does not exist.");
        }

        string name = OperatingSystem.IsWindows() ? "mutate-rust-core.exe" : "mutate-rust-core";
        string bundled = Path.Combine(AppContext.BaseDirectory, "rust", "native", RuntimeInformation.RuntimeIdentifier, name);
        if (File.Exists(bundled))
        {
            return bundled;
        }

        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string built = Path.Combine(directory.FullName, "rust", "mutate-rust-core", "target", "release", name);
            if (File.Exists(built))
            {
                return built;
            }
        }

        return null;
    }

    private static string? LocateCargo()
    {
        string name = OperatingSystem.IsWindows() ? "cargo.exe" : "cargo";
        if (Environment.GetEnvironmentVariable("CARGO") is { Length: > 0 } configured && File.Exists(configured))
        {
            return configured;
        }

        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(directory.Trim('"'), name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        string home = Environment.GetEnvironmentVariable("CARGO_HOME") is { Length: > 0 } cargoHome
            ? cargoHome
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cargo");
        string installed = Path.Combine(home, "bin", name);
        return File.Exists(installed) ? installed : null;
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

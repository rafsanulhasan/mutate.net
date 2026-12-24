using MutateNet.Core;

namespace MutateNet.Compiled;

/// <summary>An engine for compiled code: mutate-wasm-core, mutate-native-core or mutate-llvm-core.</summary>
/// <param name="Kind">What it mutates.</param>
/// <param name="CorePath">The engine's binary.</param>
public sealed record CompiledEngine(CompiledKind Kind, string CorePath)
{
    /// <summary>Finds the engine: the shipped copy, then a build in the repository.</summary>
    public static CompiledEngine Locate(CompiledKind kind) => Locate(kind, Environment.GetEnvironmentVariable, AppContext.BaseDirectory);

    /// <summary><see cref="Locate(CompiledKind)"/> with the given environment and tool folder.</summary>
    internal static CompiledEngine Locate(CompiledKind kind, Func<string, string?> variable, string toolDirectory)
    {
        if (variable(kind.EngineVariable) is { Length: > 0 } configured)
        {
            return File.Exists(configured)
                ? new CompiledEngine(kind, Path.GetFullPath(configured))
                : throw new InvalidOperationException($"{kind.EngineVariable} points to {configured}, which does not exist.");
        }

        string name = Platform.Executable(kind.EngineName, OperatingSystem.IsWindows());
        if (NativeBinaries.Bundled(kind.Component, name, toolDirectory) is { } bundled)
        {
            return new CompiledEngine(kind, bundled);
        }

        for (DirectoryInfo? directory = new(toolDirectory); directory is not null; directory = directory.Parent)
        {
            string built = Path.Combine(directory.FullName, "rust", kind.EngineName, "target", "release", name);
            if (File.Exists(built))
            {
                return new CompiledEngine(kind, built);
            }
        }

        throw new InvalidOperationException($"The {kind.Title} engine ({kind.EngineName}) was not found. Build rust/{kind.EngineName}, or set {kind.EngineVariable}.");
    }

    /// <summary>Runs the engine and returns its standard output, or throws with its error output.</summary>
    internal async Task<string> RunCoreAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        ProcessResult result = await ProcessRunner.RunAsync(CorePath, arguments, Directory.GetCurrentDirectory(), null, null, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0
            ? result.Output
            : throw new InvalidOperationException($"{Kind.EngineName} failed: {result.Error.Trim()}");
    }
}

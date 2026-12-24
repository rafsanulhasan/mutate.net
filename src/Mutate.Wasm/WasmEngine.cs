using MutateNet.Core;

namespace MutateNet.Wasm;

/// <summary>The mutate-wasm-core engine. It holds the WebAssembly runtime too, so a run needs nothing else.</summary>
/// <param name="CorePath">The mutate-wasm-core binary.</param>
public sealed record WasmEngine(string CorePath)
{
    /// <summary>Points at a mutate-wasm-core binary to use instead of the one shipped with the tool.</summary>
    public const string CoreVariable = "MUTATE_WASM_CORE";

    /// <summary>Finds the engine: the shipped copy, then a build in the repository.</summary>
    public static WasmEngine Locate() => Locate(Environment.GetEnvironmentVariable, AppContext.BaseDirectory);

    /// <summary><see cref="Locate()"/> with the given environment and tool folder.</summary>
    internal static WasmEngine Locate(Func<string, string?> variable, string toolDirectory)
    {
        if (variable(CoreVariable) is { Length: > 0 } configured)
        {
            return File.Exists(configured)
                ? new WasmEngine(Path.GetFullPath(configured))
                : throw new InvalidOperationException($"{CoreVariable} points to {configured}, which does not exist.");
        }

        string name = Platform.Executable("mutate-wasm-core", OperatingSystem.IsWindows());
        if (NativeBinaries.Bundled("wasm", name, toolDirectory) is { } bundled)
        {
            return new WasmEngine(bundled);
        }

        for (DirectoryInfo? directory = new(toolDirectory); directory is not null; directory = directory.Parent)
        {
            string built = Path.Combine(directory.FullName, "rust", "mutate-wasm-core", "target", "release", name);
            if (File.Exists(built))
            {
                return new WasmEngine(built);
            }
        }

        throw new InvalidOperationException("The WebAssembly engine (mutate-wasm-core) was not found. Build rust/mutate-wasm-core, or set MUTATE_WASM_CORE.");
    }

    /// <summary>Runs the engine and returns its standard output, or throws with its error output.</summary>
    internal async Task<string> RunCoreAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        ProcessResult result = await ProcessRunner.RunAsync(CorePath, arguments, Directory.GetCurrentDirectory(), null, null, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0
            ? result.Output
            : throw new InvalidOperationException($"mutate-wasm-core failed: {result.Error.Trim()}");
    }
}

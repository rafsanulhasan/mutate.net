using System.Diagnostics;
using System.Runtime.InteropServices;
using MutateNet.Core;

namespace MutateNet.JavaScript;

/// <summary>
/// Where Node.js and the mutate-js engine script are. The engine is the bundled <c>js/mutate-js.mjs</c> next to
/// the tool, or <c>js/src/cli.mjs</c> in a source checkout; <c>MUTATE_JS_ENGINE</c> and <c>MUTATE_NODE</c> override both.
/// The script finds and places mutants with the Rust engine (<see cref="CorePath"/>) when there is one for this
/// platform, and with Babel otherwise.
/// </summary>
/// <param name="NodePath">The node executable (a name on PATH or a full path).</param>
/// <param name="ScriptPath">The engine's entry script.</param>
public sealed record NodeEngine(string NodePath, string ScriptPath)
{
    /// <summary>The value of <see cref="CoreVariable"/> that selects the Babel engine.</summary>
    public const string Babel = "babel";

    /// <summary>The value of <c>--js-engine</c> that selects the Rust engine.</summary>
    public const string Rust = "rust";

    /// <summary>The Rust engine binary, or a path override, or <see cref="Babel"/>.</summary>
    public const string CoreVariable = "MUTATE_JS_CORE";

    /// <summary>The Rust engine (mutate-js-core) binary, or null to find and place mutants with Babel.</summary>
    public string? CorePath { get; init; }

    /// <summary>"Rust" or "Babel", for the run's output.</summary>
    public string EngineName => CorePath is null ? "Babel" : "Rust";

    /// <summary>
    /// Finds the engine, or throws <see cref="InvalidOperationException"/> with what to do about it.
    /// <paramref name="analysis"/> is <see cref="Rust"/>, <see cref="Babel"/> or null; null takes the Rust engine
    /// when one is found and Babel otherwise. <see cref="CoreVariable"/> overrides it.
    /// </summary>
    public static NodeEngine Locate(string? analysis = null) => Locate(analysis, Environment.GetEnvironmentVariable, AppContext.BaseDirectory);

    /// <summary><see cref="Locate(string?)"/> with the given environment and tool folder.</summary>
    internal static NodeEngine Locate(string? analysis, Func<string, string?> variable, string toolDirectory) =>
        LocateScript(variable, toolDirectory) with { CorePath = LocateCore(analysis, variable(CoreVariable), toolDirectory) };

    /// <summary>The Rust engine binary to use, or null for Babel. <paramref name="configured"/> is <see cref="CoreVariable"/>'s value.</summary>
    internal static string? LocateCore(string? analysis, string? configured, string toolDirectory)
    {
        if (analysis is not (null or Rust or Babel))
        {
            throw new InvalidOperationException($"Unknown JavaScript engine '{analysis}'. Use rust or babel.");
        }

        if (configured is { Length: > 0 })
        {
            if (configured.Equals(Babel, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return File.Exists(configured)
                ? Path.GetFullPath(configured)
                : throw new InvalidOperationException($"{CoreVariable} points to {configured}, which does not exist.");
        }

        if (analysis == Babel)
        {
            return null;
        }

        string? found = FindCore(toolDirectory);
        return found is null && analysis == Rust
            ? throw new InvalidOperationException($"The Rust JavaScript engine is not built for {RuntimeInformation.RuntimeIdentifier}. Use --js-engine babel, or set {CoreVariable} to a mutate-js-core binary.")
            : found;
    }

    /// <summary>The bundled binary for this platform, or the one cargo built in a source checkout.</summary>
    private static string? FindCore(string toolDirectory)
    {
        string name = Platform.Executable("mutate-js-core", OperatingSystem.IsWindows());
        string? bundled = NativeBinaries.Bundled("js", name, toolDirectory);
        if (bundled is not null)
        {
            return bundled;
        }

        for (DirectoryInfo? directory = new(toolDirectory); directory is not null; directory = directory.Parent)
        {
            string built = Path.Combine(directory.FullName, "rust", "mutate-js-core", "target", "release", name);
            if (File.Exists(built))
            {
                return built;
            }
        }

        return null;
    }

    private static NodeEngine LocateScript(Func<string, string?> variable, string toolDirectory)
    {
        string node = variable("MUTATE_NODE") is { Length: > 0 } n ? n : "node";
        if (variable("MUTATE_JS_ENGINE") is { Length: > 0 } configured)
        {
            return File.Exists(configured)
                ? new NodeEngine(node, Path.GetFullPath(configured))
                : throw new InvalidOperationException($"MUTATE_JS_ENGINE points to {configured}, which does not exist.");
        }

        string bundled = Path.Combine(toolDirectory, "js", "mutate-js.mjs");
        if (File.Exists(bundled))
        {
            return new NodeEngine(node, bundled);
        }

        // A source checkout: walk up to the repository's js/ folder.
        for (DirectoryInfo? directory = new(toolDirectory); directory is not null; directory = directory.Parent)
        {
            string source = Path.Combine(directory.FullName, "js", "src", "cli.mjs");
            if (File.Exists(source) && Directory.Exists(Path.Combine(directory.FullName, "js", "node_modules")))
            {
                return new NodeEngine(node, source);
            }
        }

        throw new InvalidOperationException("The mutate-js engine was not found next to the tool. Set MUTATE_JS_ENGINE to its mutate-js.mjs.");
    }

    /// <summary>A start info that runs the engine with the given arguments, with redirected standard streams.</summary>
    public ProcessStartInfo StartInfo(string workingDirectory, IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var info = new ProcessStartInfo(NodePath)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        info.ArgumentList.Add(ScriptPath);
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        // Always set, so a value inherited from the caller's environment cannot pick another engine.
        info.Environment[CoreVariable] = CorePath ?? Babel;

        // Keep colour codes out of the protocol and the error messages.
        info.Environment["NO_COLOR"] = "1";
        info.Environment["FORCE_COLOR"] = "0";
        return info;
    }

    /// <summary>The engine arguments that select files and mutators.</summary>
    public static IEnumerable<string> FilterArguments(string root, Core.MutationFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        yield return "--root";
        yield return root;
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

    /// <summary>Runs the engine to completion and returns its standard output, or throws with its error output.</summary>
    public async Task<string> RunAsync(string workingDirectory, IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        ProcessStartInfo info = StartInfo(workingDirectory, arguments);
        using Process process = StartProcess(info);
        process.StandardInput.Close();
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        string output = await stdout.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"mutate-js {info.ArgumentList[1]} failed: {(await stderr.ConfigureAwait(false)).Trim()}");
        }

        return output;
    }

    /// <summary>Starts a process, turning "node is not installed" into a message that says so.</summary>
    internal static Process StartProcess(ProcessStartInfo info)
    {
        try
        {
            return Process.Start(info)!;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"Could not start Node.js ({info.FileName}): {ex.Message}. Install Node.js 20 or later, or set MUTATE_NODE.", ex);
        }
    }
}

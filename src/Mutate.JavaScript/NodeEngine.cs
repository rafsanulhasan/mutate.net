using System.Diagnostics;

namespace MutateNet.JavaScript;

/// <summary>
/// Where Node.js and the mutate-js engine script are. The engine is the bundled <c>js/mutate-js.mjs</c> next to
/// the tool, or <c>js/src/cli.mjs</c> in a source checkout; <c>MUTATE_JS_ENGINE</c> and <c>MUTATE_NODE</c> override both.
/// </summary>
/// <param name="NodePath">The node executable (a name on PATH or a full path).</param>
/// <param name="ScriptPath">The engine's entry script.</param>
public sealed record NodeEngine(string NodePath, string ScriptPath)
{
    /// <summary>Finds the engine, or throws <see cref="InvalidOperationException"/> with what to do about it.</summary>
    public static NodeEngine Locate()
    {
        string node = Environment.GetEnvironmentVariable("MUTATE_NODE") is { Length: > 0 } n ? n : "node";
        if (Environment.GetEnvironmentVariable("MUTATE_JS_ENGINE") is { Length: > 0 } configured)
        {
            return File.Exists(configured)
                ? new NodeEngine(node, Path.GetFullPath(configured))
                : throw new InvalidOperationException($"MUTATE_JS_ENGINE points to {configured}, which does not exist.");
        }

        string bundled = Path.Combine(AppContext.BaseDirectory, "js", "mutate-js.mjs");
        if (File.Exists(bundled))
        {
            return new NodeEngine(node, bundled);
        }

        // A source checkout: walk up to the repository's js/ folder.
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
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
            throw new InvalidOperationException($"mutate-js {string.Join(' ', info.ArgumentList.Skip(1).Take(1))} failed: {(await stderr.ConfigureAwait(false)).Trim()}");
        }

        return output;
    }

    /// <summary>Starts a process, turning "node is not installed" into a message that says so.</summary>
    internal static Process StartProcess(ProcessStartInfo info)
    {
        try
        {
            return Process.Start(info) ?? throw new InvalidOperationException($"Could not start {info.FileName}.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"Could not start Node.js ({info.FileName}): {ex.Message}. Install Node.js 20 or later, or set MUTATE_NODE.", ex);
        }
    }
}

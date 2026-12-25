using MutateNet.Core;

namespace MutateNet.Mtp;

/// <summary>
/// A test application compiled to WebAssembly (a <c>net11.0-browser</c> or <c>browser-wasm</c> test project). It runs
/// under Node.js, from a copy published next to its build output.
/// </summary>
public static class WasmTestApplication
{
    /// <summary>The environment variable that names the Node.js to use.</summary>
    public const string NodeVariable = "MUTATE_NODE";

    private const string PublishFolder = "mutate-wasm";

    /// <summary>True when a built test application runs in WebAssembly.</summary>
    public static bool Is(string testApplication) =>
        File.Exists(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(testApplication))!, "dotnet.native.wasm"));

    /// <summary>The script that starts the published copy.</summary>
    public static string DotnetScript(string testApplication) =>
        Path.Combine(PublishDirectory(testApplication), "wwwroot", "_framework", "dotnet.js");

    /// <summary>The Node.js to run it with.</summary>
    public static string Node(Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return variable(NodeVariable) is { Length: > 0 } node ? node : "node";
    }

    /// <summary>
    /// The arguments that publish the project for <see cref="DotnetScript"/>: every file under its plain name and
    /// assemblies as they are, so that a mutated one can take the place of the original; nothing trimmed away or
    /// compiled ahead of time.
    /// </summary>
    internal static IEnumerable<string> PublishArguments(string testProject, string testApplication, string? framework, IEnumerable<string> properties) =>
    [
        "publish", testProject, "-nologo", "-v:q",
        .. framework is null ? (string[])[] : ["-f", framework],
        .. properties,
        "-p:PublishTrimmed=false", "-p:RunAOTCompilation=", "-p:WasmEnableWebcil=false",
        "-p:WasmFingerprintAssets=false", "-p:WasmFingerprintDotnetJs=false", "-p:CompressionEnabled=false",
        $"-p:PublishDir={PublishDirectory(testApplication)}{Path.DirectorySeparatorChar}",
    ];

    /// <summary>Why the Node.js that <paramref name="node"/> names cannot be used, or null.</summary>
    internal static async Task<string?> NodeProblemAsync(string node, CancellationToken cancellationToken)
    {
        try
        {
            ProcessResult result = await ProcessRunner.RunAsync(node, ["--version"], Path.GetTempPath(), null, null, cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 ? null : $"'{node} --version' failed (exit code {result.ExitCode}).";
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    private static string PublishDirectory(string testApplication) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(testApplication))!, PublishFolder);
}

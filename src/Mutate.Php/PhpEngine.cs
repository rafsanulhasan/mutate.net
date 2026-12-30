using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Php;

/// <summary>What a PHP run needs: the mutate-tree-core engine and the PHP that runs the project's tests.</summary>
/// <param name="Core">The engine.</param>
/// <param name="PhpPath">The php program.</param>
public sealed record PhpEngine(TreeEngine Core, string PhpPath)
{
    /// <summary>Points at the php to run the tests with.</summary>
    public const string PhpVariable = "MUTATE_PHP";

    /// <summary>Finds the engine and PHP: <c>MUTATE_PHP</c>, else php on the PATH.</summary>
    public static PhpEngine Locate() => Locate(TreeEngine.Locate, Environment.GetEnvironmentVariable);

    /// <summary><see cref="Locate()"/> with the given engine and environment.</summary>
    internal static PhpEngine Locate(Func<TreeEngine> core, Func<string, string?> variable) =>
        new(core(), ToolPath.Find("php", PhpVariable, variable) ?? throw new InvalidOperationException($"PHP was not found. Put php on the PATH, or set {PhpVariable}."));

    /// <summary>
    /// The environment PHP runs in: <paramref name="runtime"/>'s ini file on top of PHP's own loads the switch before every
    /// script, also in processes that the tests start. Xdebug would only slow the run down.
    /// </summary>
    internal static Dictionary<string, string?> ProcessEnvironment(string runtime) => ProcessEnvironment(runtime, Environment.GetEnvironmentVariable);

    /// <summary><see cref="ProcessEnvironment(string)"/> on top of the given environment.</summary>
    internal static Dictionary<string, string?> ProcessEnvironment(string runtime, Func<string, string?> variable) => new(StringComparer.Ordinal)
    {
        // An empty folder stands for PHP's own.
        ["PHP_INI_SCAN_DIR"] = variable("PHP_INI_SCAN_DIR") + Path.PathSeparator + Path.Combine(runtime, "ini"),
        ["XDEBUG_MODE"] = "off",
        ["MUTATE_ACTIVE"] = null,
        ["MUTATE_CONSTANT"] = null,
        ["MUTATE_HIT_LIMIT"] = null,
        ["MUTATE_LIMIT_OF_OTHERS"] = null,
        ["MUTATE_COVERAGE_DIR"] = null,
        ["MUTATE_MAIN"] = null,
    };
}

using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Java;

/// <summary>What a Java run needs: the mutate-tree-core engine and a JDK.</summary>
/// <param name="Core">The engine.</param>
/// <param name="JavaPath">The java program of a JDK, version 11 or later.</param>
public sealed record JavaEngine(TreeEngine Core, string JavaPath)
{
    /// <summary>Points at the java to compile the mutants and run the tests with.</summary>
    public const string JavaVariable = "MUTATE_JAVA";

    /// <summary>Reads an environment variable; Maven and Gradle are found through it.</summary>
    internal Func<string, string?> Variable { get; init; } = Environment.GetEnvironmentVariable;

    /// <summary>Finds the engine and Java: <c>MUTATE_JAVA</c>, else the JDK of <c>JAVA_HOME</c>, else java on the PATH.</summary>
    public static JavaEngine Locate() => Locate(TreeEngine.Locate, Environment.GetEnvironmentVariable);

    /// <summary><see cref="Locate()"/> with the given engine and environment.</summary>
    internal static JavaEngine Locate(Func<TreeEngine> core, Func<string, string?> variable)
    {
        string? home = variable(JavaVariable) is { Length: > 0 } ? null : variable("JAVA_HOME");
        string? ofHome = string.IsNullOrEmpty(home) ? null : Path.Combine(home, "bin", Platform.Executable("java", OperatingSystem.IsWindows()));
        string java = File.Exists(ofHome) ? ofHome : ToolPath.Find("java", JavaVariable, variable)
            ?? throw new InvalidOperationException($"Java was not found. Install a JDK (11 or later) and set JAVA_HOME, put java on the PATH, or set {JavaVariable}.");
        return new JavaEngine(core(), java) { Variable = variable };
    }
}

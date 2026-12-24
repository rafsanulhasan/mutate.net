using MutateNet.Tree;

namespace MutateNet.Cpp;

/// <summary>What a C or C++ run needs: the mutate-tree-core engine and CMake.</summary>
/// <param name="Core">The engine.</param>
/// <param name="CMakePath">The cmake program, version 3.15 or later.</param>
public sealed record CppEngine(TreeEngine Core, string CMakePath)
{
    /// <summary>Points at the cmake to use; the ctest next to it lists the tests.</summary>
    public const string CMakeVariable = "MUTATE_CMAKE";

    /// <summary>Reads an environment variable.</summary>
    internal Func<string, string?> Variable { get; init; } = Environment.GetEnvironmentVariable;

    /// <summary>The ctest that belongs to cmake.</summary>
    public string CTestPath => Path.Combine(Path.GetDirectoryName(CMakePath)!, "ctest" + Path.GetExtension(CMakePath));

    /// <summary>Finds the engine and CMake: <c>MUTATE_CMAKE</c>, else cmake on the PATH.</summary>
    public static CppEngine Locate() => Locate(TreeEngine.Locate, Environment.GetEnvironmentVariable);

    /// <summary><see cref="Locate()"/> with the given engine and environment.</summary>
    internal static CppEngine Locate(Func<TreeEngine> core, Func<string, string?> variable)
    {
        string cmake = ToolPath.Find("cmake", CMakeVariable, variable)
            ?? throw new InvalidOperationException($"CMake was not found. Install CMake 3.15 or later (https://cmake.org), put it on the PATH, or set {CMakeVariable}.");
        return new CppEngine(core(), cmake) { Variable = variable };
    }
}

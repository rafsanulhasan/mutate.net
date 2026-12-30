using MutateNet.Core;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Cpp.Tests;

public sealed class CppEngineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-cpp-engine-").FullName;

    public void Dispose() => TestFolder.Delete(_root);

    [Fact]
    public void CMake_comes_from_the_variable_or_the_path_and_CTest_is_next_to_it()
    {
        string own = Path.Combine(_root, "my-cmake.exe");
        string onPath = Path.Combine(_root, Platform.Executable("cmake", OperatingSystem.IsWindows()));
        File.WriteAllText(own, "");
        File.WriteAllText(onPath, "");

        CppEngine engine = CppEngine.Locate(() => new TreeEngine("core"), v => v == "MUTATE_CMAKE" ? own : null);
        Assert.Multiple(
            () => (engine.CMakePath, engine.CTestPath, engine.Core.CorePath, engine.Variable("MUTATE_CMAKE")).ShouldBe((own, Path.Combine(_root, "ctest.exe"), "core", own)),
            () => CppEngine.Locate(() => new TreeEngine("core"), v => v == "PATH" ? _root : null).CMakePath.ShouldBe(onPath),
            () => Should.Throw<InvalidOperationException>(() => CppEngine.Locate(() => new TreeEngine("core"), _ => null)).Message.ShouldBe("CMake was not found. Install CMake 3.15 or later (https://cmake.org), put it on the PATH, or set MUTATE_CMAKE."));
    }
}

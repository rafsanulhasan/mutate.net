using MutateNet.Core;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Java.Tests;

public sealed class JavaEngineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-java-engine-").FullName;
    private readonly Dictionary<string, string?> _variables = new(StringComparer.Ordinal);

    public void Dispose() => TestFolder.Delete(_root);

    private string Touch(params string[] path)
    {
        string file = Path.Combine([_root, .. path]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "");
        return file;
    }

    private JavaEngine Locate() => JavaEngine.Locate(() => new TreeEngine("core"), _variables.GetValueOrDefault);

    [Fact]
    public void Java_comes_from_the_variable_then_JAVA_HOME_then_the_path()
    {
        string name = Platform.Executable("java", OperatingSystem.IsWindows());
        string own = Touch("own", "java");
        string home = Touch("home", "bin", name);
        string path = Touch("path", name);
        _variables["PATH"] = Path.Combine(_root, "path");
        Locate().JavaPath.ShouldBe(path);
        _variables["JAVA_HOME"] = "";
        Locate().JavaPath.ShouldBe(path);
        _variables["JAVA_HOME"] = Path.Combine(_root, "nothing");
        Locate().JavaPath.ShouldBe(path);
        _variables["JAVA_HOME"] = Path.Combine(_root, "home");
        Locate().JavaPath.ShouldBe(home);
        _variables["MUTATE_JAVA"] = "";
        Locate().JavaPath.ShouldBe(home);
        _variables["MUTATE_JAVA"] = own;

        JavaEngine engine = Locate();

        Assert.Multiple(
            () => (engine.JavaPath, engine.Core.CorePath).ShouldBe((own, "core")),
            () => engine.Variable("MUTATE_JAVA").ShouldBe(own));
    }

    [Fact]
    public void Without_Java_the_message_says_what_to_do() =>
        Should.Throw<InvalidOperationException>(Locate).Message.ShouldBe("Java was not found. Install a JDK (11 or later) and set JAVA_HOME, put java on the PATH, or set MUTATE_JAVA.");
}

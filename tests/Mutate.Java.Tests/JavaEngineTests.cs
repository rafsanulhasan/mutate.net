using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Java.Tests;

public sealed class JavaEngineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-java-engine-").FullName;
    private readonly Dictionary<string, string?> _variables = new(StringComparer.Ordinal);

    public void Dispose() => Directory.Delete(_root, recursive: true);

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
        Assert.Equal(path, Locate().JavaPath);
        _variables["JAVA_HOME"] = "";
        Assert.Equal(path, Locate().JavaPath);
        _variables["JAVA_HOME"] = Path.Combine(_root, "nothing");
        Assert.Equal(path, Locate().JavaPath);
        _variables["JAVA_HOME"] = Path.Combine(_root, "home");
        Assert.Equal(home, Locate().JavaPath);
        _variables["MUTATE_JAVA"] = "";
        Assert.Equal(home, Locate().JavaPath);
        _variables["MUTATE_JAVA"] = own;

        JavaEngine engine = Locate();

        Assert.Equal((own, "core"), (engine.JavaPath, engine.Core.CorePath));
        Assert.Equal(own, engine.Variable("MUTATE_JAVA"));
    }

    [Fact]
    public void Without_Java_the_message_says_what_to_do() =>
        Assert.Equal(
            "Java was not found. Install a JDK (11 or later) and set JAVA_HOME, put java on the PATH, or set MUTATE_JAVA.",
            Assert.Throws<InvalidOperationException>(Locate).Message);
}

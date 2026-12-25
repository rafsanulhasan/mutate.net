namespace MutateNet.Tree.Tests;

public sealed class ToolPathTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-tool-").FullName;
    private readonly Dictionary<string, string?> _variables = [];

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Touch(string folder)
    {
        string path = Path.Combine(_root, folder, ToolPath.Names("tool", OperatingSystem.IsWindows())[0]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    [Fact]
    public void The_first_one_on_the_path_is_taken()
    {
        string first = Touch("one");
        Touch("two");
        _variables["PATH"] = string.Join(Path.PathSeparator, Path.Combine(_root, "none"), Path.Combine(_root, "one"), Path.Combine(_root, "two"));

        Assert.Equal(first, ToolPath.Find("tool", "TOOL", _variables.GetValueOrDefault));
        Assert.Null(ToolPath.Find("other", "TOOL", _variables.GetValueOrDefault));
    }

    [Fact]
    public void The_variable_comes_before_the_path_and_must_exist()
    {
        string own = Touch("own");
        _variables["PATH"] = Path.GetDirectoryName(Touch("one"));
        _variables["TOOL"] = own;
        Assert.Equal(own, ToolPath.Find("tool", "TOOL", _variables.GetValueOrDefault));

        _variables["TOOL"] = own + "x";
        Assert.Equal($"TOOL points to {own}x, which does not exist.", Assert.Throws<InvalidOperationException>(() => ToolPath.Find("tool", "TOOL", _variables.GetValueOrDefault)).Message);
    }

    [Fact]
    public void On_Windows_a_program_can_be_a_batch_file()
    {
        Assert.Equal(["mvn.exe", "mvn.cmd", "mvn.bat"], ToolPath.Names("mvn", windows: true));
        Assert.Equal(["mvn"], ToolPath.Names("mvn", windows: false));
    }

    [Fact]
    public void Without_a_path_there_is_no_program()
    {
        Assert.Multiple(
            () => ToolPath.Find("tool", null, _ => null).ShouldBeNull(),
            () => Should.Throw<ArgumentNullException>(() => ToolPath.Find("tool", null, null!)).ParamName.ShouldBe("variable"));
    }
}

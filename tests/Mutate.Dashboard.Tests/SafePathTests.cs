using Shouldly;

namespace MutateNet.Dashboard.Tests;

/// <summary>Nothing outside a project's folder is found.</summary>
public sealed class SafePathTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-path-").FullName;

    public SafePathTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        File.WriteAllText(Path.Combine(_root, "src", "a.cs"), "");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("/a", "/a", true)]
    [InlineData("/a/", "/a", true)]
    [InlineData("/a", "/a/", true)]
    [InlineData("/a", "/a/b/c", true)]
    [InlineData("/a", "/a/../b", false)]
    [InlineData("/a", "/ab", false)]
    [InlineData("/a/b", "/a", false)]
    [InlineData("/", "/a", true)]
    public void A_folder_contains_itself_and_what_is_below(string root, string path, bool contains) =>
        SafePath.Contains(root, path).ShouldBe(contains);

    [Fact]
    public void Upper_and_lower_case_differ_where_they_do_for_the_system() =>
        SafePath.Contains("/a", "/A/b").ShouldBe(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS());

    [Fact]
    public void What_exists_below_the_root_is_found()
    {
        string file = Path.Combine(_root, "src", "a.cs");

        Assert.Multiple(
            () => SafePath.Find(_root, "src/a.cs").ShouldBe(file),
            () => SafePath.Find(_root + "/", "src/").ShouldBe(Path.Combine(_root, "src")),
            () => SafePath.Find(_root, file).ShouldBe(file),
            () => SafePath.Find(_root, "").ShouldBe(_root),
            () => SafePath.Find(Path.GetRelativePath(Environment.CurrentDirectory, _root), "src/a.cs").ShouldBe(file));
    }

    [Theory]
    [InlineData("src/b.cs")]
    [InlineData("..")]
    [InlineData("src/a.cs\0")]
    public void Nothing_else_is_found(string path) =>
        Should.NotThrow(() => SafePath.Find(_root, path)).ShouldBeNull();

    [Theory]
    [InlineData("link")]
    [InlineData("link/")]
    [InlineData("link/a.cs")]
    public void Nothing_behind_a_link_is_found(string path)
    {
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(_root, "link"), Path.Combine(_root, "src"));
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows without the right to make links.");
        }

        SafePath.Find(_root, path).ShouldBeNull();
    }
}

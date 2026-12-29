namespace MutateNet.Core.Tests;

/// <summary>Which changes in a project's folder change its hash, on which the verdicts of most languages depend.</summary>
public sealed class ProjectFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-files-").FullName;

    public ProjectFilesTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        Write("shop/package.json", "{}");
        Write("shop/src/sums.js", "import '../../shared/rules.js';");
        Write("shared/rules.js", "1");
        Write("unrelated/other.js", "1");
        Write("shop/node_modules/rates/package.json", """{ "version": "1.0.0", "description": "a" }""");
        Write("shop/node_modules/@scope/part/package.json", """{ "version": "1.0.0" }""");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string relative, string text)
    {
        string path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string? Hash(params string[] leaveOut) => ProjectFiles.Hash(Path.Combine(_root, "shop"), leaveOut.Select(l => Path.Combine(_root, l)));

    [Theory]
    [InlineData("shop/src/sums.js", "import '../../shared/rules.js'; //", true)]
    [InlineData("shop/new.txt", "1", true)]
    [InlineData("shared/rules.js", "2", true)]
    [InlineData("shop/node_modules/rates/package.json", """{ "version": "2.0.0", "description": "a" }""", true)]
    [InlineData("shop/node_modules/@scope/part/package.json", """{ "version": "2.0.0" }""", true)]
    [InlineData("shop/node_modules/rates/package.json", "no JSON", true)]
    [InlineData("shop/node_modules/rates/package.json", """{ "version": "1.0.0", "description": "b" }""", false)]
    [InlineData("unrelated/other.js", "2", false)]
    [InlineData("shop/.mutate/report.json", "1", false)]
    [InlineData("shop/run.log", "1", false)]
    [InlineData("shop/.DS_Store", "1", false)]
    [InlineData("shop/coverage/lcov.info", "1", false)]
    [InlineData("shop/coverage/rules.js", "1", true)]
    [InlineData("shop/target/a.txt", "1", true)]
    public void A_file_counts_when_tests_can_depend_on_it(string file, string text, bool counts)
    {
        string before = Hash().ShouldNotBeNull();

        Write(file, text);

        (Hash() != before).ShouldBe(counts);
    }

    [Theory]
    [InlineData("Cargo.toml", "target")]
    [InlineData("build.gradle", "build")]
    [InlineData("composer.json", "vendor")]
    [InlineData("shop.csproj", "bin")]
    public void Build_output_does_not_count(string project, string folder)
    {
        Write("shop/" + project, "");
        string before = Hash().ShouldNotBeNull();

        Write($"shop/{folder}/out.txt", "1");

        Hash().ShouldBe(before);
    }

    [Fact]
    public void What_Composer_installed_counts()
    {
        Write("shop/composer.json", "{}");
        string before = Hash().ShouldNotBeNull();

        Write("shop/vendor/composer/installed.json", "[1]");

        Hash().ShouldNotBe(before);
    }

    [Fact]
    public void The_same_files_have_the_same_hash_in_another_folder_and_with_other_line_ends()
    {
        Write("shop/lines.txt", "a\nb");
        string before = Hash().ShouldNotBeNull();
        string moved = Path.Combine(_root, "moved");
        Directory.CreateDirectory(moved);
        foreach (string folder in (string[])[".git", "shop", "shared", "unrelated"])
        {
            Directory.Move(Path.Combine(_root, folder), Path.Combine(moved, folder));
        }

        File.WriteAllText(Path.Combine(moved, "shop", "lines.txt"), "a\r\nb");

        ProjectFiles.Hash(Path.Combine(moved, "shop"), []).ShouldBe(before);
    }

    [Fact]
    public void What_is_left_out_does_not_count()
    {
        string before = Hash("shop/mutate.json").ShouldNotBeNull();

        Write("shop/mutate.json", "{}");

        Assert.Multiple(
            () => Hash("shop/mutate.json").ShouldBe(before),
            () => Hash().ShouldNotBe(before));
    }

    [Theory]
    [InlineData("package.json", """{ "workspaces": ["shop"] }""", true)]
    [InlineData("package.json", "{}", false)]
    [InlineData("pnpm-workspace.yaml", "", true)]
    public void Other_packages_of_the_same_workspace_count(string file, string text, bool workspace)
    {
        Write(file, text);

        string root = ProjectFiles.WorkspaceOf(Path.Combine(_root, "shop"));

        root.ShouldBe(workspace ? _root : Path.Combine(_root, "shop"));
    }

    [Fact]
    public void A_file_that_cannot_be_read_leaves_no_hash()
    {
        using var held = new FileStream(Path.Combine(_root, "shop", "src", "sums.js"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Hash().ShouldBeNull();
    }

    [Fact]
    public void No_folder_and_no_list_are_errors() => Assert.Multiple(
        () => Should.Throw<ArgumentNullException>(() => ProjectFiles.Hash(null!, [])),
        () => Should.Throw<ArgumentNullException>(() => ProjectFiles.Hash(_root, null!)));
}

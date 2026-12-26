using System.Text.Json;

namespace MutateNet.Core.Tests;

public sealed class StrykerReportTests
{
    // On Windows a full path starts with a drive.
    private static readonly string s_drive = Path.GetPathRoot(Path.GetFullPath("/"))!;

    private static string Full(string path) => Path.Combine(s_drive, path.Replace('/', Path.DirectorySeparatorChar));

    private static StrykerReport Create(params (string Project, string[] Files)[] projects)
    {
        int id = 0;
        MutationReport report = Sample.Report(null, [.. projects.Select(p =>
            Sample.Project(p.Project, Full(p.Project), "elm", [.. p.Files.Select(f => Sample.Mutant(++id, MutantStatus.Killed, file: f))]))]);
        return StrykerReport.Create(report, MutationThresholds.Default, (project, file) => project.Name + " " + file);
    }

    [Fact]
    public async Task A_run_with_every_outcome()
    {
        MutationReport full = Sample.Full();
        StrykerReport report = StrykerReport.Create(full, new MutationThresholds(90, 65.5, 12.25), Sample.FullSource);
        Assert.Equal(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath("/repo/src/web/package.json"))), report.ProjectRoot);

        using var stream = new MemoryStream();
        await report.WriteAsync(stream, TestContext.Current.CancellationToken);

        string json = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        Assert.Equal(json, report.ToJson());
        Approved.Matches("full.stryker.json", json.Replace(JsonSerializer.Serialize(report.ProjectRoot), "\"/repo/src\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Paths_are_relative_to_the_deepest_folder_of_all_projects()
    {
        StrykerReport report = Create(("repo/src/a/b/b.proj", ["x.cs", "../../lib/y.cs"]), ("repo/src/ab/ab.proj", ["x.cs"]), ("repo/src/a/c/c.proj", ["z/x.cs"]));

        Assert.Equal(Full("repo/src"), report.ProjectRoot);
        Assert.Equal(["a/b/x.cs", "a/c/z/x.cs", "ab/x.cs", "lib/y.cs"], report.Files.Keys);
    }

    [Theory]
    [InlineData("repo/a/one.proj", "repo/a/two.proj", "repo/a")]
    [InlineData("repo/one.proj", "repo/a/two.proj", "repo")]
    [InlineData("repo/a/two.proj", "repo/one.proj", "repo")]
    [InlineData("one/one.proj", "two/two.proj", "")]
    [InlineData("one.proj", "two/two.proj", "")]
    public void The_root_holds_every_project(string first, string second, string root) =>
        Assert.Equal(Full(root), Create((first, []), (second, [])).ProjectRoot);

    [Fact]
    public void The_root_of_a_drive_is_a_folder_too()
    {
        MutationReport report = Sample.Report(null, Sample.Project("p", s_drive, "elm", [Sample.Mutant(1, MutantStatus.Killed, file: "x.elm")]));

        StrykerReport stryker = StrykerReport.Create(report, MutationThresholds.Default, (_, _) => null);

        Assert.Equal(s_drive, stryker.ProjectRoot);
        Assert.Equal(["x.elm"], stryker.Files.Keys);
    }

    [Fact]
    public void A_run_without_projects_has_no_root()
    {
        StrykerReport report = Create();

        Assert.Null(report.ProjectRoot);
        Assert.Empty(report.Files);
        Assert.Null(report.TestFiles);
    }

    [Fact]
    public void Only_a_full_path_outside_the_root_stays_as_it_is()
    {
        string inside = Full("repo/gen/a.cs"), outside = Full("other/b.cs");

        StrykerReport report = Create(("repo/p.proj", [inside, outside]));

        Assert.Equal([outside.Replace('\\', '/'), "gen/a.cs"], report.Files.Keys.Order(StringComparer.Ordinal).Reverse().OrderBy(k => k == "gen/a.cs"));
    }

    [Fact]
    public void A_file_of_two_projects_is_listed_once_with_the_mutants_of_both()
    {
        StrykerReport report = Create(("repo/a/a.proj", ["../shared/x.cs"]), ("repo/b/b.proj", ["../shared/x.cs"]));

        (string key, StrykerFile file) = Assert.Single(report.Files);
        Assert.Equal("shared/x.cs", key);
        Assert.Equal("repo/a/a.proj ../shared/x.cs", file.Source);
        Assert.Equal(["1", "2"], file.Mutants.Select(m => m.Id));
    }

    [Theory]
    [InlineData("Page.razor", "cshtml")]
    [InlineData("Page.cshtml", "cshtml")]
    [InlineData("a.TSX", "typescript")]
    [InlineData("a.mts", "typescript")]
    [InlineData("a.cts", "typescript")]
    [InlineData("a.jsx", "javascript")]
    [InlineData("a.mjs", "javascript")]
    [InlineData("a.cjs", "javascript")]
    [InlineData("a.txt", "elm")]
    public void Files_have_the_language_of_their_extension_or_else_of_the_project(string file, string language) =>
        Assert.Equal(language, Assert.Single(Create(("p/p.proj", [file])).Files).Value.Language);

    [Fact]
    public void Missing_arguments_are_named()
    {
        MutationReport report = Sample.Report();

        Assert.Throws<ArgumentNullException>("report", () => StrykerReport.Create(null!, MutationThresholds.Default, (_, _) => null));
        Assert.Throws<ArgumentNullException>("thresholds", () => StrykerReport.Create(report, null!, (_, _) => null));
        Assert.Throws<ArgumentNullException>("readSource", () => StrykerReport.Create(report, MutationThresholds.Default, null!));
    }

    [Theory]
    [InlineData("csharp", ".cs")]
    [InlineData("cshtml", ".razor", ".cshtml")]
    [InlineData("typescript", ".ts", ".tsx", ".mts", ".cts")]
    [InlineData("javascript", ".js", ".jsx", ".mjs", ".cjs")]
    [InlineData("rust", ".rs")]
    [InlineData("go", ".go")]
    [InlineData("python", ".py")]
    [InlineData("java", ".java")]
    [InlineData("c", ".c")]
    [InlineData("cpp", ".cc", ".cpp", ".cxx", ".c++", ".hh", ".hpp", ".hxx", ".h++")]
    [InlineData("asm", ".s", ".asm", ".nasm")]
    [InlineData("php", ".PHP")]
    [InlineData("elm", ".elm", ".h", "")]
    public void The_language_of_a_file_follows_its_extension(string language, params string[] extensions)
    {
        StrykerReport report = Create(("repo/one.proj", [.. extensions.Select(e => "a" + e)]));

        Assert.Multiple(
            () => Assert.All(report.Files.Values, f => f.Language.ShouldBe(language)),
            () => report.Files.Count.ShouldBe(extensions.Length));
    }
}

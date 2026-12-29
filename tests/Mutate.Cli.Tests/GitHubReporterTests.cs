using MutateNet.Core;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>The job summary and the annotations of the github reporter.</summary>
public sealed class GitHubReporterTests
{
    private static readonly string s_workspace = Path.GetFullPath("/repo");

    private static string Annotate(MutationReport report, string? workspace = null, string actions = "true", string? currentDirectory = null)
    {
        using var output = new StringWriter();
        GitHubReporter.WriteAnnotations(report, output, name => name switch { "GITHUB_ACTIONS" => actions, "GITHUB_WORKSPACE" => workspace, _ => null }, currentDirectory ?? s_workspace);
        return output.ToString().ReplaceLineEndings("\n");
    }

    [Fact]
    public void The_summary_of_one_project_is_the_markdown_report_and_an_empty_line()
    {
        MutationReport report = Report(("Shop", [Mutant(1, MutantStatus.Killed)]));

        Assert.Equal(ReportFormats.Markdown(report, 20, MutationThresholds.Default) + Environment.NewLine, GitHubReporter.Summary(report, MutationThresholds.Default));
    }

    [Fact]
    public void The_summary_of_several_projects_has_a_table_of_them()
    {
        MutationReport report = Report(
            ["no build"],
            ("Shop", [Mutant(1, MutantStatus.Killed), Mutant(2, MutantStatus.Killed), Mutant(3, MutantStatus.Survived), Mutant(4, MutantStatus.Timeout), Mutant(5, MutantStatus.HitLimit), Mutant(6, MutantStatus.HitLimit), Mutant(7, MutantStatus.CompileError), Mutant(8, MutantStatus.Unconfirmed)]),
            ("Bank", []));

        Assert.Equal(
            ReportFormats.Markdown(report, 20, MutationThresholds.Default).ReplaceLineEndings("\n") + """

            | Project | Mutants | Killed | Timeouts | Hit limits | Survived | Score | Unconfirmed | Compile errors |
            | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
            | Shop | 6 | 2 | 1 | 2 | 1 | 83.3% | 1 | 1 |
            | Bank (failed) | 0 | 0 | 0 | 0 | 0 | n/a | 0 | 0 |


            """.ReplaceLineEndings("\n"),
            GitHubReporter.Summary(report, MutationThresholds.Default).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void An_annotation_says_where_the_survivor_is_and_what_changed()
    {
        Assert.Equal(
            "::warning file=Shop/Shop.cs,line=3,col=5,endLine=3,title=Survived mutant%3A rel.lt-to-le::Mutant 7 survived: a < b -> a <= b (rel.lt-to-le). No test failed with this change.\n",
            Annotate(Report(("Shop", [Mutant(6, MutantStatus.Killed), Mutant(7, MutantStatus.Survived)]))));
    }

    [Fact]
    public void Annotations_escape_what_ends_a_property_or_a_line()
    {
        Assert.Equal(
            "::warning file=Shop/50%25%2Ca.cs,line=3,col=5,endLine=3,title=Survived mutant%3A m::Mutant 1 survived: a, %25 b -> c: d (m). No test failed with this change.\n",
            Annotate(Report(("Shop", [Mutant(1, MutantStatus.Survived, "m", "50%,a.cs", original: "a,\r\n   % b", replacement: "\nc: d\n")]))));
    }

    [Fact]
    public void Annotations_cut_texts_of_more_than_80_characters()
    {
        string line = Annotate(Report(("Shop", [Mutant(1, MutantStatus.Survived, original: new string('a', 80), replacement: new string('b', 81))])));

        Assert.Contains($"survived: {new string('a', 80)} -> {new string('b', 77)}... (rel", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Files_are_relative_to_the_workspace_and_without_one_to_the_current_folder()
    {
        MutationReport report = Report(("Shop", [Mutant(1, MutantStatus.Survived)]));
        string shop = Path.GetFullPath("/repo/Shop");

        Assert.StartsWith("::warning file=Shop.cs,", Annotate(report, workspace: shop), StringComparison.Ordinal);
        Assert.StartsWith("::warning file=Shop.cs,", Annotate(report, workspace: "", currentDirectory: shop), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData("", false)]
    public void Annotations_are_only_for_GitHub_Actions(string actions, bool written) =>
        Assert.Equal(written, Annotate(Report(("Shop", [Mutant(1, MutantStatus.Survived)])), actions: actions).Length > 0);

    [Fact]
    public void Only_the_first_50_survivors_are_annotated()
    {
        static MutationReport Survivors(int count) => Report(("Shop", [.. Enumerable.Range(1, count).Select(i => Mutant(i, MutantStatus.Survived))]));

        Assert.Equal(50, Annotate(Survivors(50)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        string[] lines = Annotate(Survivors(53)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(51, lines.Length);
        Assert.Contains("Mutant 50 survived", lines[49], StringComparison.Ordinal);
        Assert.Equal("::notice title=mutate.net::3 more surviving mutants are not annotated; see the job summary or the report.", lines[50]);
    }

    [Fact]
    public void A_file_name_may_hold_line_ends() =>
        Assert.StartsWith("::warning file=Shop/a%0D%0Ab.cs,", Annotate(Report(("Shop", [Mutant(1, MutantStatus.Survived, file: "a\r\nb.cs")]))), StringComparison.Ordinal);

    [Fact]
    public void Code_keeps_its_own_spaces()
    {
        Assert.Contains("survived: a  <\tb c -> ", Annotate(Report(("Shop", [Mutant(1, MutantStatus.Survived, original: "a  <\tb\n  c")]))), StringComparison.Ordinal);
    }
}

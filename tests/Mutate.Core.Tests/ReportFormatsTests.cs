namespace MutateNet.Core.Tests;

public sealed class ReportFormatsTests
{
    private static Mutant M(int id, int line, MutantStatus status, string original = "a < b", string replacement = "a <= b") => new()
    {
        Id = id,
        Key = new MutantKey((ulong)id),
        MutatorId = "rel.lt-to-le",
        Description = "< to <=",
        FilePath = "src/Calc.cs",
        Location = new SourceLocation(line, 5, line, 10, 0, 5),
        OriginalText = original,
        ReplacementText = replacement,
        Status = status,
        CoveringTests = 2,
    };

    private static MutationReport Report(params Mutant[] mutants) =>
        MutationReport.Create("1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddSeconds(3), [new MutationBuildResult
        {
            ProjectName = "Calc",
            ProjectPath = "/repo/Calc.csproj",
            Language = "csharp",
            Mutants = mutants,
            Timings = new PhaseTimings(),
        }]);

    [Fact]
    public void Markdown_lists_the_score_and_every_survivor()
    {
        string markdown = ReportFormats.Markdown(Report(M(1, 3, MutantStatus.Killed), M(2, 4, MutantStatus.Survived, "x | y", "x & y")));

        Assert.Contains("**Score 50.0%**", markdown, StringComparison.Ordinal);
        Assert.Contains("| 1 | 1 | 0 | 0 | 0 | 0 | 0 | 2 |", markdown, StringComparison.Ordinal);
        Assert.Contains("| `src/Calc.cs:4` | `x \\| y` → `x & y` | rel.lt-to-le | 2 |", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void Html_marks_mutated_lines_and_escapes_source()
    {
        string html = ReportFormats.Html(
            Report(M(1, 2, MutantStatus.Survived, "a < b", "a <= b")),
            (_, _) => "class C\n{ bool F(int a, int b) => a < b; }\n");

        Assert.StartsWith("<!DOCTYPE html>", html, StringComparison.Ordinal);
        Assert.Contains("<tr class=\"line survived\"><td class=\"n\">2</td>", html, StringComparison.Ordinal);
        Assert.Contains("{ bool F(int a, int b) =&gt; a &lt; b; }", html, StringComparison.Ordinal);
        Assert.Contains("<code>a &lt;= b</code>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("a < b; }", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Html_lists_mutants_when_the_source_cannot_be_read()
    {
        string html = ReportFormats.Html(Report(M(1, 2, MutantStatus.Killed)), (_, _) => null);

        Assert.Contains("Source not available", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"status killed\">Killed</span>", html, StringComparison.Ordinal);
    }
}

namespace MutateNet.Site.Tests;

public sealed class FactsTests : IDisposable
{
    private readonly TestRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    [Fact]
    public void Reads_the_version_the_tagline_and_the_languages_from_the_README()
    {
        Dictionary<string, string> facts = Should.NotThrow(() => Facts.Read(_repository.Root));

        Assert.Multiple(
            () => facts["version"].ShouldBe("1.2.3"),
            () => facts["tagline"].ShouldBe("Fast &amp; small."),
            () => facts["languages"].ShouldBe("<li><b>C#</b><span>449 mutators</span></li>\n<li class=\"experimental\"><b>Java</b><span>127 mutators</span></li>\n"));
    }

    [Fact]
    public void Draws_the_times_of_the_docs_with_the_longer_one_over_the_whole_width()
    {
        Dictionary<string, string> facts = Facts.Read(_repository.Root);

        Assert.Multiple(
            () => facts["speed-calculator"].ShouldBe(Row("C#", "25", "30.0 s", "Stryker.NET", "100", "2 min") + Row("C", "100", "2.0 s", "Mull", "50", "1.0 s")),
            () => facts["speed-bank"].ShouldBe(Row("Go", "25", "1 min 30 s", "Gremlins", "100", "6 min")),
            () => facts["speed-mutato"].ShouldBe(Row("Calculator, F#", "25", "10.0 s", "Mutato", "100", "40.0 s")));
    }

    [Theory]
    [InlineData("README.md", "is the newest release", "is new", "README.md does not say the newest release (\"Status: … is the newest release\")")]
    [InlineData("README.md", "**Fast & small.**", "Fast.", "README.md does not say the tagline, in bold under the title")]
    [InlineData("README.md", "| Language |", "| Tongue |", "README.md has no table with the columns Language, Mutators, Of them")]
    [InlineData("docs/comparison.md", "| Sample |", "| Example |", "docs/comparison.md has no table with the columns Sample, Other tool, mutate.net, Other tool's time")]
    [InlineData("docs/comparison.md", "| 30.0 s |", "| soon |", "docs/comparison.md: \"soon\" in the column mutate.net is no time")]
    [InlineData("docs/benchmarks.md", "| Calculator, F# | Mutato 0.9.10 | 40.0 s (39.0 to 41.0) |", "", "docs/benchmarks.md: Calculator, F# needs a row for mutate.net and one for Mutato")]
    public void Says_what_it_cannot_find(string file, string old, string text, string problem)
    {
        _repository.Replace(file, old, text);

        Should.Throw<SiteException>(() => Facts.Read(_repository.Root)).Problems.ShouldBe([problem]);
    }

    [Theory]
    [InlineData("0.7 s", 0.7, "0.7 s")]
    [InlineData("77.1 s", 77.1, "77.1 s")]
    [InlineData("17 min 38 s", 1058, "17 min 38 s")]
    [InlineData("2 h 5 min", 7500, "2 h 5 min")]
    [InlineData("1 h 2 min 3 s", 3723, "1 h 2 min 3 s")]
    [InlineData("3 h", 10800, "3 h")]
    [InlineData("12.1 s (11.7 to 12.2)", 12.1, "12.1 s")]
    [InlineData("4 min (3 runs)", 240, "4 min")]
    public void Reads_times(string text, double seconds, string trimmed)
    {
        bool read = Duration.TryParse(text, out double value);

        Assert.Multiple(() => read.ShouldBeTrue(), () => value.ShouldBe(seconds, 0.0001), () => Duration.Trim(text).ShouldBe(trimmed));
    }

    [Theory]
    [InlineData("")]
    [InlineData("n/a")]
    [InlineData("12")]
    [InlineData("about 3 s")]
    public void Does_not_read_other_text_as_a_time(string text)
    {
        bool read = Duration.TryParse(text, out double value);

        Assert.Multiple(() => read.ShouldBeFalse(), () => value.ShouldBe(0));
    }

    private static string Row(string project, string ours, string ourTime, string tool, string theirs, string theirTime) =>
        $"<li><b>{project}</b><div class=\"bar ours\"><span>mutate.net</span><i><u style=\"width:{ours}%\"></u></i><em>{ourTime}</em></div>"
        + $"<div class=\"bar theirs\"><span>{tool}</span><i><u style=\"width:{theirs}%\"></u></i><em>{theirTime}</em></div></li>\n";
}

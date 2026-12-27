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
    public void Draws_the_times_of_the_docs_with_the_longest_one_over_the_whole_width()
    {
        Dictionary<string, string> facts = Facts.Read(_repository.Root);

        const string noFSharp = "<div class=\"bar none\"><span>Stryker.NET</span><em>does not mutate F#</em></div>";
        Assert.Multiple(
            () => facts["speed-calculator"].ShouldBe(
                Group("C#", Bar("mutate.net", "12.5", "10.0 s", "49/50"), Bar("Mutato", "25", "20.0 s", "34/35"), Bar("Stryker.NET", "100", "1 min 20 s", "20/30"))
                + Group("F#", Bar("mutate.net", "25", "10.0 s", "44/45"), Bar("Mutato", "100", "40.0 s", "24/25"), noFSharp)),
            () => facts["speed-bank"].ShouldBe(
                Group("C#", Bar("mutate.net", "25", "60.0 s", "2,500/3,000"), Bar("Mutato", "37.5", "90.0 s", "1,500/2,000"), Bar("Stryker.NET", "100", "4 min", "200/300"))
                + Group("F#", Bar("mutate.net", "100", "80.0 s", "2,400/2,900"), Bar("Mutato", "75", "60.0 s", "1,400/1,900"), noFSharp)),
            () => facts["speed-itself"].ShouldBe(
                Group("C#", Bar("mutate.net", "48", "2 h", "1,000/1,001"), Bar("Mutato", "24", "1 h", "500/501"), Bar("Stryker.NET", "100", "4 h 10 min", "700/800"))));
    }

    [Theory]
    [InlineData("README.md", "is the newest release", "is new", "README.md does not say the newest release (\"Status: … is the newest release\")")]
    [InlineData("README.md", "**Fast & small.**", "Fast.", "README.md does not say the tagline, in bold under the title")]
    [InlineData("README.md", "| Language |", "| Tongue |", "README.md has no table with the columns Language, Mutators, Of them")]
    [InlineData("docs/comparison.md", "| | mutate.net |", "| What | mutate.net |", "docs/comparison.md has no table with the columns , mutate.net, Stryker.NET, Mutato")]
    [InlineData("docs/comparison.md", "| Killed |", "| Dead |", "docs/comparison.md has no row \"Killed\" for mutate.net's own code")]
    [InlineData("docs/comparison.md", "| 500 of 501 |", "| 500 |", "docs/comparison.md: \"500\" is not \"killed of mutants\"")]
    [InlineData("docs/comparison.md", "| 4 h 10 min |", "| long |", "docs/comparison.md: \"long\" in the column Stryker.NET is no time")]
    [InlineData("docs/benchmarks.md", "| 4 min |", "| soon |", "docs/benchmarks.md: \"soon\" in the column Wall time is no time")]
    [InlineData("docs/benchmarks.md", "| Mutato 0.9.10 | 25 |", "| Mutant 0.9.10 | 25 |", "docs/benchmarks.md has no row for Mutato on Calculator, F#, unit and integration")]
    [InlineData("docs/benchmarks.md", "First run (3 runs)", "First run", "docs/benchmarks.md has no table with the columns Project and tests, Tool, Killed, Mutants, First run (3 runs)")]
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

    private static string Group(string language, params string[] bars) => $"<li><b>{language}</b>{string.Concat(bars)}</li>\n";

    private static string Bar(string tool, string width, string time, string mutants) =>
        $"<div class=\"bar {(tool == "mutate.net" ? "ours" : "theirs")}\"><span>{tool}</span><i><u style=\"width:{width}%\"></u></i><em>{time}</em><em>{mutants}</em></div>";
}

using MutateNet.Core;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary><c>report survivors</c> and <c>report mutant</c>: their whole output, and what they refuse.</summary>
public sealed class ReportCommandTests : IDisposable
{
    private readonly CliSandbox _box = new();

    public void Dispose() => _box.Dispose();

    private static readonly string s_repo = Path.GetFullPath("/repo").Replace('\\', '/');

    private async Task WriteAsync(MutationReport report)
    {
        await using FileStream stream = File.Create(_box.Write(".mutate/mutate-report.json"));
        await report.WriteAsync(stream, TestContext.Current.CancellationToken);
    }

    private Task<(int Exit, string Output, string Error)> RunAsync(params string[] args) => _box.RunAsync(["report", .. args]);

    private static Mutant Full() => new()
    {
        Id = 12,
        Key = new MutantKey(12),
        MutatorId = "rel.lt-to-le",
        Description = "< to <=",
        FilePath = "Shop.cs",
        Location = new SourceLocation(3, 5, 4, 10, 0, 5),
        OriginalText = "a\r\n   < b",
        ReplacementText = "a <= b",
        Status = MutantStatus.Killed,
        StatusReason = "because",
        CoveringTests = 3,
        KillingTest = "ShopTests.Compares",
        TestMilliseconds = 12.345,
        Reused = true,
        Origin = "il",
    };

    [Fact]
    public async Task Survivors_are_listed_by_project_file_line_and_id()
    {
        await WriteAsync(Report(
            ("Shop", [Mutant(3, MutantStatus.Survived, line: 9), Mutant(2, MutantStatus.Survived, original: "a\n  < b"), Mutant(1, MutantStatus.Survived), Mutant(4, MutantStatus.Killed), Mutant(5, MutantStatus.Survived, file: "A.cs", line: 99)]),
            ("Bills", [Mutant(123456, MutantStatus.Survived)])));

        Assert.Equal((0, """
            5 surviving mutant(s)
              #123456 Bills/Shop.cs:3:5  a < b -> a <= b  (rel.lt-to-le)
              #5     Shop/A.cs:99:5  a < b -> a <= b  (rel.lt-to-le)
              #1     Shop/Shop.cs:3:5  a < b -> a <= b  (rel.lt-to-le)
              #2     Shop/Shop.cs:3:5  a < b -> a <= b  (rel.lt-to-le)
              #3     Shop/Shop.cs:9:5  a < b -> a <= b  (rel.lt-to-le)

            """.ReplaceLineEndings("\n"), ""), await RunAsync("survivors"));
        Assert.Equal("1 surviving mutant(s)\n  #5     Shop/A.cs:99:5  a < b -> a <= b  (rel.lt-to-le)\n", (await RunAsync("survivors", "--file", "A.cs")).Output);
        Assert.StartsWith("4 surviving mutant(s)\n", (await RunAsync("survivors", "--file", "Shop/*")).Output, StringComparison.Ordinal);
        Assert.StartsWith("2 surviving mutant(s)\n", (await RunAsync("survivors", "--file", "A.cs", "--file", "Bills/*")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_project_is_not_named()
    {
        await WriteAsync(Report(("Shop", [Mutant(1, MutantStatus.Survived)])));

        Assert.Equal("1 surviving mutant(s)\n  #1     Shop.cs:3:5  a < b -> a <= b  (rel.lt-to-le)\n", (await RunAsync("survivors", "--format", "text")).Output);
        Assert.Equal(
            """{"count":1,"survivors":[{"id":1,"project":"Shop","file":"Shop.cs","line":3,"column":5,"mutator":"rel.lt-to-le","original":"a < b","replacement":"a <= b"}]}""" + "\n",
            (await RunAsync("survivors", "--format", "json")).Output);
    }

    [Fact]
    public async Task A_mutant_is_shown_with_everything_known_about_it()
    {
        await WriteAsync(Report(("Shop", [Full(), Mutant(13, MutantStatus.NoCoverage)])));
        string key = new MutantKey(12).ToString();

        Assert.Equal((0, $"""
            Mutant    12 (key {key})
            Status    Killed: because (reused from an earlier run)
            Project   Shop ({s_repo}/Shop/Shop.csproj)
            Location  Shop.cs:3:5-4:10
            Mutator   rel.lt-to-le: < to <=
            Change    a < b -> a <= b
            Tests     3 covering; killed by ShopTests.Compares; ran 12 ms
            Origin    il

            """.ReplaceLineEndings("\n"), ""), await RunAsync("mutant", "12"));
        string json = (await RunAsync("mutant", key.ToUpperInvariant(), "--format", "json")).Output;
        Assert.Equal(
            $$"""{"id":12,"key":"{{key}}","status":"Killed","statusReason":"because","project":"Shop","projectPath":"{{s_repo}}/Shop/Shop.csproj","file":"Shop.cs","line":3,"column":5,"endLine":4,"endColumn":10,"mutator":"rel.lt-to-le","description":"< to <=","original":"a/r/n   < b","replacement":"a <= b","coveringTests":3,"killingTest":"ShopTests.Compares","testMilliseconds":12.3,"reused":true}""" + "\n",
            json.Replace("//", "/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task What_is_not_known_about_a_mutant_is_left_out()
    {
        await WriteAsync(Report(("Shop", [Mutant(13, MutantStatus.NoCoverage)])));

        Assert.Equal($"""
            Mutant    13 (key {new MutantKey(13)})
            Status    NoCoverage
            Project   Shop ({s_repo}/Shop/Shop.csproj)
            Location  Shop.cs:3:5-3:10
            Mutator   rel.lt-to-le: < to <=
            Change    a < b -> a <= b
            Tests     coverage not recorded

            """.ReplaceLineEndings("\n"), (await RunAsync("mutant", "13")).Output);
        string json = (await RunAsync("mutant", "13", "--format", "json")).Output;
        Assert.EndsWith("\"replacement\":\"a <= b\",\"reused\":false}\n", json, StringComparison.Ordinal);
        Assert.Contains("\"status\":\"NoCoverage\",\"project\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mistakes_are_named()
    {
        const string Usage = """
            Usage: mutate report survivors [--report <path>] [--file <glob>] [--format json|text]
                   mutate report mutant <id> [--report <path>] [--format json|text]
                   mutate report suggest-tests [--report <path>] [--file <glob>] [--mutant <id>] [--max-suggestions <n>] [--model <id>] [--output <file>] [--dry-run]

            """;
        Assert.Equal((2, "", Usage.ReplaceLineEndings("\n")), await RunAsync());
        Assert.Equal((2, "", Usage.ReplaceLineEndings("\n")), await RunAsync("everything"));
        Assert.Equal((2, "", "Unknown format 'xml'. Use text or json.\n"), await RunAsync("survivors", "--format", "xml"));
        Assert.Equal((1, "", "~/.mutate/mutate-report.json not found. Run 'mutate' first, or pass the report with --report <path>.\n"), await RunAsync("survivors"));

        await WriteAsync(Report(("Shop", [Mutant(1)])));
        Assert.Equal((2, "", "Usage: mutate report mutant <id>: the mutant's id (from 'report survivors' or the report) or its 32-digit key.\n"), await RunAsync("mutant"));
        Assert.Equal((1, "", "No mutant 2 in ~/.mutate/mutate-report.json.\n"), await RunAsync("mutant", "2"));
        Assert.Equal((1, "", "No mutant x in ~/.mutate/mutate-report.json.\n"), await RunAsync("mutant", "x"));

        _box.Write("null.json", "null");
        Assert.Equal((1, "", "~/null.json is empty.\n"), await RunAsync("survivors", "--report", "null.json"));
        _box.Write("bad.json", "{");
        (int exit, _, string error) = await RunAsync("survivors", "--report", "bad.json");
        Assert.Equal(1, exit);
        Assert.StartsWith("~/bad.json is not a mutate.net report: ", error, StringComparison.Ordinal);
    }
}

using System.Text.Json;
using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary><c>report suggest-tests</c>: prompts, test-file discovery, reply parsing and output, with a fake model.</summary>
public sealed class SuggestTestsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-suggest-").FullName;
    private readonly Func<string, ITestSuggester> _factory = TestSuggestions.SuggesterFactory;

    public SuggestTestsTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        Directory.CreateDirectory(Path.Combine(_root, "src", "Calc"));
        Directory.CreateDirectory(Path.Combine(_root, "src", "Calc.Tests"));
        Directory.CreateDirectory(Path.Combine(_root, "bench", "Other.Tests"));
        File.WriteAllText(Path.Combine(_root, "src", "Calc", "Calc.csproj"), "<Project />");
        File.WriteAllText(Path.Combine(_root, "src", "Calc", "Calculator.cs"), """
            namespace Calc;

            public static class Calc
            {
                public static bool Less(int a, int b) => a < b;
            }
            """);
        // Named after the type, not the file: found through the declared type name.
        File.WriteAllText(Path.Combine(_root, "src", "Calc.Tests", "CalcTests.cs"), """
            namespace Calc.Tests;

            public sealed class CalcTests
            {
                [Fact]
                public void Less_is_true_below() => Assert.True(Calc.Less(1, 2));
            }
            """);
        // Mentions the file stem more often, but sits farther away.
        File.WriteAllText(Path.Combine(_root, "bench", "Other.Tests", "CalculatorTests.cs"), "// Calculator Calculator Calculator Calculator Calc");
    }

    public void Dispose()
    {
        TestSuggestions.SuggesterFactory = _factory;
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }

    private static Mutant M(int id, MutantStatus status, string original = "a < b", string replacement = "a <= b") => new()
    {
        Id = id,
        Key = new MutantKey((ulong)id),
        MutatorId = "rel.lt-to-le",
        Description = "< to <=",
        FilePath = "Calculator.cs",
        Location = new SourceLocation(5, 47, 5, 52, 0, 5),
        OriginalText = original,
        ReplacementText = replacement,
        Status = status,
        CoveringTests = status == MutantStatus.Survived ? 1 : 0,
    };

    private async Task<string> WriteReportAsync(params Mutant[] mutants)
    {
        MutationReport report = MutationReport.Create("1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, [new MutationBuildResult
        {
            ProjectName = "Calc",
            ProjectPath = Path.Combine(_root, "src", "Calc", "Calc.csproj"),
            Language = "csharp",
            Mutants = mutants,
            Timings = new PhaseTimings(),
        }]);
        string path = Path.Combine(_root, ".mutate", "mutate-report.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using FileStream stream = File.Create(path);
        await report.WriteAsync(stream, TestContext.Current.CancellationToken);
        return path;
    }

    private static async Task<(int Exit, string Output, string Error)> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = await CliApp.RunAsync(args, "dotnet mutate", output, error, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString());
    }

    private sealed class FakeSuggester(Func<TestSuggestionPrompt, string> reply) : ITestSuggester
    {
        public List<TestSuggestionPrompt> Prompts { get; } = [];

        public string Model => "fake-model";

        public Task<string> SuggestAsync(TestSuggestionPrompt prompt, CancellationToken cancellationToken)
        {
            lock (Prompts)
            {
                Prompts.Add(prompt);
            }

            return Task.FromResult(reply(prompt));
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public void Finds_the_closest_test_file_that_names_the_source_or_its_types()
    {
        string? found = TestSuggestions.FindTestFile(Path.Combine(_root, "src", "Calc"), "Calculator.cs");

        Assert.Equal(Path.Combine(_root, "src", "Calc.Tests", "CalcTests.cs"), found);
    }

    [Fact]
    public async Task Sends_the_mutant_source_and_example_test_and_writes_the_proposed_test()
    {
        string report = await WriteReportAsync(M(1, MutantStatus.Killed), M(2, MutantStatus.Survived), M(3, MutantStatus.NoCoverage, "a", "b"));
        var fake = new FakeSuggester(p => p.User.Contains("a <= b", StringComparison.Ordinal)
            ? "Equal inputs tell them apart: the original returns false.\n\n```csharp\n[Fact]\npublic void Less_is_false_for_equal() => Assert.False(Calc.Less(2, 2));\n```\n"
            : "EQUIVALENT: renaming cannot change behavior.");
        TestSuggestions.SuggesterFactory = _ => fake;
        string output = Path.Combine(_root, "out", "suggested.md");

        (int exit, string text, string error) = await RunAsync("report", "suggest-tests", "--report", report, "--output", output);

        Assert.Equal(CliApp.Success, exit);
        Assert.Equal("", error);
        Assert.Equal(2, fake.Prompts.Count);
        TestSuggestionPrompt prompt = fake.Prompts.Single(p => p.User.Contains("a <= b", StringComparison.Ordinal));
        Assert.Contains("Status: survived, 1 test(s) run this code", prompt.User, StringComparison.Ordinal);
        Assert.Contains(">>    5      public static bool Less(int a, int b) => a < b;", prompt.User, StringComparison.Ordinal);
        Assert.Contains("Example test file ../Calc.Tests/CalcTests.cs:", prompt.User, StringComparison.Ordinal);
        Assert.Contains("Less_is_true_below", prompt.User, StringComparison.Ordinal);
        Assert.Contains("EQUIVALENT:", prompt.System, StringComparison.Ordinal);
        Assert.Contains("1 test(s) proposed, 1 mutant(s) look equivalent, 0 failed", text, StringComparison.Ordinal);

        string markdown = await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken);
        Assert.Contains("Proposed by fake-model.", markdown, StringComparison.Ordinal);
        Assert.Contains("## #2 Calc/Calculator.cs:5", markdown, StringComparison.Ordinal);
        Assert.Contains("```csharp\n[Fact]\npublic void Less_is_false_for_equal() => Assert.False(Calc.Less(2, 2));\n```", markdown.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("Looks equivalent: renaming cannot change behavior.", markdown, StringComparison.Ordinal);
        // Survivors come before uncovered mutants.
        Assert.True(markdown.IndexOf("## #2", StringComparison.Ordinal) < markdown.IndexOf("## #3", StringComparison.Ordinal));
        Assert.DoesNotContain("## #1", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dry_run_sends_nothing_and_json_lists_the_prompts()
    {
        string report = await WriteReportAsync(M(2, MutantStatus.Survived), M(3, MutantStatus.Survived, "a", "b"));
        TestSuggestions.SuggesterFactory = _ => throw new InvalidOperationException("no model in a dry run");
        string output = Path.Combine(_root, "dry.md");

        (int exit, string text, _) = await RunAsync("report", "suggest-tests", "--report", report, "--output", output, "--dry-run", "--max-suggestions", "1", "--format", "json");

        Assert.Equal(CliApp.Success, exit);
        using JsonDocument json = JsonDocument.Parse(text);
        Assert.False(json.RootElement.TryGetProperty("model", out _));
        Assert.Equal(2, json.RootElement.GetProperty("candidates").GetInt32());
        JsonElement only = Assert.Single(json.RootElement.GetProperty("suggestions").EnumerateArray());
        Assert.Equal("dry-run", only.GetProperty("verdict").GetString());
        Assert.Contains("Original code:", only.GetProperty("prompt").GetString(), StringComparison.Ordinal);
        Assert.Contains("nothing was sent", await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Picks_mutants_by_id_and_reports_failures()
    {
        string report = await WriteReportAsync(M(2, MutantStatus.Survived), M(3, MutantStatus.Survived, "a", "b"));
        var fake = new FakeSuggester(_ => throw new TestSuggestionException("the model declined to answer"));
        TestSuggestions.SuggesterFactory = _ => fake;

        (int exit, string text, _) = await RunAsync("report", "suggest-tests", "--report", report, "--mutant", "3", "--output", Path.Combine(_root, "f.md"));

        Assert.Equal(CliApp.Failure, exit);
        Assert.Single(fake.Prompts);
        Assert.Contains("#3", text, StringComparison.Ordinal);
        Assert.Contains("failed: the model declined to answer", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rejects_a_bad_max_and_says_when_nothing_survived()
    {
        string report = await WriteReportAsync(M(1, MutantStatus.Killed));

        (int badExit, _, string badError) = await RunAsync("report", "suggest-tests", "--report", report, "--max-suggestions", "0");
        (int exit, string text, _) = await RunAsync("report", "suggest-tests", "--report", report);

        Assert.Equal(CliApp.UsageError, badExit);
        Assert.Contains("--max-suggestions", badError, StringComparison.Ordinal);
        Assert.Equal(CliApp.Success, exit);
        Assert.Contains("nothing to suggest", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Parses_replies_without_a_code_block_as_failures()
    {
        var row = new RunRecord.SurvivorRow(
            new ReportProject("Calc", "Calc.csproj", "csharp", null, [], []), new ReportFile("Calculator.cs", []), M(2, MutantStatus.Survived));

        Assert.Equal("error", TestSuggestions.Parse(row, "I am not sure.", null).Verdict);
        Assert.Equal("error", TestSuggestions.Parse(row, "  ", null).Verdict);
        TestSuggestion test = TestSuggestions.Parse(row, "Why.\n```\ncode();\n", null);
        Assert.Equal("test", test.Verdict);
        Assert.Equal("code();", test.Code);
        Assert.Equal("Why.", test.Explanation);
    }
}

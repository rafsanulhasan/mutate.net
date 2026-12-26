using System.Net;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using MutateNet.Core;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>The exact prompts, files and messages of <c>report suggest-tests</c>; the model is a fake.</summary>
public sealed class TestSuggestionTests : IDisposable
{
    private readonly CliSandbox _box = new();
    private readonly List<string> _models = [];
    private readonly List<TestSuggestionPrompt> _prompts = [];
    private Func<TestSuggestionPrompt, Task<string>> _reply = _ => Task.FromResult("");

    public TestSuggestionTests()
    {
        _box.Host = _box.Host with
        {
            Suggester = model =>
            {
                _models.Add(model);
                return new Suggester(this);
            },
        };
    }

    public void Dispose() => _box.Dispose();

    private sealed class Suggester(TestSuggestionTests owner) : ITestSuggester
    {
        public string Model => "fake-model";

        public Task<string> SuggestAsync(TestSuggestionPrompt prompt, CancellationToken cancellationToken)
        {
            lock (owner._prompts)
            {
                owner._prompts.Add(prompt);
            }

            return owner._reply(prompt);
        }

        public void Dispose()
        {
        }
    }

    private static RunRecord.SurvivorRow Row(Mutant mutant, string language = "csharp") =>
        new(new ReportProject("Shop", "Shop.csproj", language, null, [], []), new ReportFile(mutant.FilePath, []), mutant);

    /// <summary>A report of the project src/Shop/Shop.csproj in .mutate.</summary>
    private async Task ReportAsync(string language, params Mutant[] mutants)
    {
        string project = _box.Write("src/Shop/Shop.csproj", "<Project />");
        MutationReport report = MutationReport.Create("1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, [new MutationBuildResult
        {
            ProjectName = "Shop",
            ProjectPath = project,
            Language = language,
            Mutants = mutants,
            Timings = new PhaseTimings(),
        }]);
        await using FileStream stream = File.Create(_box.Write(".mutate/mutate-report.json"));
        await report.WriteAsync(stream, TestContext.Current.CancellationToken);
    }

    private Task<(int Exit, string Output, string Error)> RunAsync(params string[] args) => _box.RunAsync(["report", "suggest-tests", .. args]);

    [Fact]
    public void The_whole_name_of_what_a_file_declares() =>
        TestSuggestions.DeclaredNames("public class   Order2 { }\ntrait Shop_A;\nenum No;").ShouldBe(["Order2", "Shop_A"]);

    [Fact]
    public async Task Writes_what_the_model_answered_for_each_mutant()
    {
        _box.Write(".git/HEAD");
        _box.Write("tests/Shop.Tests/ShopTests.cs", "class ShopTests { Shop shop; }\n");
        await ReportAsync(
            "csharp",
            Mutant(1, MutantStatus.NoCoverage), Mutant(2, MutantStatus.Survived, original: "a\n  < `b`"), Mutant(3, MutantStatus.Survived, line: 4), Mutant(4, MutantStatus.Survived, line: 5), Mutant(5, MutantStatus.Killed));
        _reply = prompt =>
            prompt.User.Contains("line 4", StringComparison.Ordinal) ? Task.FromResult("  Same.\nEQUIVALENT:  cannot differ. ")
            : prompt.User.Contains("line 5", StringComparison.Ordinal) ? throw new TestSuggestionException("declined")
            : prompt.User.Contains("no coverage", StringComparison.Ordinal) ? Task.FromResult("```cs\nTest1();\n```")
            : Task.FromResult("Equal inputs.\n```cs\nTest2(\"\"\"````\"\"\");\n```\nBye.");

        (int exit, string output, string error) = await RunAsync();

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal([ClaudeTestSuggester.DefaultModel], _models);
        Assert.Equal("""
            Asking fake-model for tests that kill 4 of 4 mutant(s)...
              #2     Shop.cs:3  rel.lt-to-le: test proposed
              #3     Shop.cs:4  rel.lt-to-le: looks equivalent
              #4     Shop.cs:5  rel.lt-to-le: failed: declined
              #1     Shop.cs:3  rel.lt-to-le: test proposed
            2 test(s) proposed, 1 mutant(s) look equivalent, 1 failed. Written to ~/.mutate/suggested-tests.md.
            Review each test before adding it: run it on the original code (it must pass), then rerun mutate.net.

            """.ReplaceLineEndings("\n"), output);
        Assert.Equal("""
            # Suggested tests for surviving mutants

            Proposed by fake-model. Review each test before adding it: it must pass on the original code, and the mutant should be killed when you run mutate.net again.

            ## #2 Shop/Shop.cs:3

            - Mutator: `rel.lt-to-le` (< to <=), survived
            - Change: `a < 'b'` → `a <= b`
            - Example test file: `tests/Shop.Tests/ShopTests.cs`

            Equal inputs.

            `````csharp
            Test2("=x=````=x=");
            `````

            ## #3 Shop/Shop.cs:4

            - Mutator: `rel.lt-to-le` (< to <=), survived
            - Change: `a < b` → `a <= b`
            - Example test file: `tests/Shop.Tests/ShopTests.cs`

            Looks equivalent: cannot differ.

            ## #4 Shop/Shop.cs:5

            - Mutator: `rel.lt-to-le` (< to <=), survived
            - Change: `a < b` → `a <= b`
            - Example test file: `tests/Shop.Tests/ShopTests.cs`

            No suggestion: declined

            ## #1 Shop/Shop.cs:3

            - Mutator: `rel.lt-to-le` (< to <=), no coverage
            - Change: `a < b` → `a <= b`
            - Example test file: `tests/Shop.Tests/ShopTests.cs`

            ```csharp
            Test1();
            ```

            """.ReplaceLineEndings("\n").Replace("\"=x=", "\"\"\"", StringComparison.Ordinal).Replace("=x=\"", "\"\"\"", StringComparison.Ordinal),
            _box.Read(".mutate/suggested-tests.md").ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Json_has_the_code_or_the_reason_of_each_mutant()
    {
        _box.Write(".git/HEAD");
        _box.Write("tests/Shop.Tests/ShopTests.cs", "class ShopTests { Shop shop; }\n");
        await ReportAsync("csharp", Mutant(1, MutantStatus.NoCoverage), Mutant(2, MutantStatus.Survived));
        _reply = prompt => Task.FromResult(prompt.User.Contains("no coverage", StringComparison.Ordinal) ? "EQUIVALENT: same" : "Why.\n```\na < b;\n```");

        (int exit, string output, _) = await RunAsync("--format", "json", "--model", "other", "--output", "out/tests.md");

        Assert.Equal(0, exit);
        Assert.Equal(["other"], _models);
        Assert.Equal(
            """{"model":"fake-model","output":"~/out/tests.md","candidates":2,"suggestions":["""
            + """{"id":2,"key":"KEY2","project":"Shop","file":"Shop.cs","line":3,"mutator":"rel.lt-to-le","status":"Survived","verdict":"test","explanation":"Why.","code":"a < b;","testFile":"tests/Shop.Tests/ShopTests.cs"},"""
            + """{"id":1,"key":"KEY1","project":"Shop","file":"Shop.cs","line":3,"mutator":"rel.lt-to-le","status":"NoCoverage","verdict":"equivalent","explanation":"same","testFile":"tests/Shop.Tests/ShopTests.cs"}]}"""
            + "\n",
            output.Replace(new MutantKey(1).ToString(), "KEY1", StringComparison.Ordinal).Replace(new MutantKey(2).ToString(), "KEY2", StringComparison.Ordinal));
        Assert.True(File.Exists(_box.PathOf("out", "tests.md")));
    }

    [Fact]
    public async Task A_dry_run_writes_the_prompts()
    {
        await ReportAsync("csharp", Mutant(2, MutantStatus.Survived), Mutant(3, MutantStatus.Survived));

        (int exit, string output, _) = await RunAsync("--dry-run", "--max-suggestions", "1");

        Assert.Equal(0, exit);
        Assert.Empty(_models);
        Assert.Equal("""
            Writing the prompts for 1 of 2 mutant(s); nothing is sent (--dry-run).
              #2     Shop.cs:3  rel.lt-to-le: prompt written
            Prompts written to ~/.mutate/suggested-tests.md.
            Review each test before adding it: run it on the original code (it must pass), then rerun mutate.net.

            """.ReplaceLineEndings("\n"), output);
        Assert.Equal("""
            # Suggested tests for surviving mutants

            These are the prompts `report suggest-tests` would send (`--dry-run`); nothing was sent.

            ## #2 Shop/Shop.cs:3

            - Mutator: `rel.lt-to-le` (< to <=), survived
            - Change: `a < b` → `a <= b`

            <details><summary>Prompt</summary>

            ````text
            Language: csharp
            Project: Shop
            File: Shop.cs, line 3, column 5
            Status: survived
            Mutator: rel.lt-to-le: < to <=

            Original code:
            ```
            a < b
            ```
            Mutated code:
            ```
            a <= b
            ```
            No existing test file was found for this code; use the usual test framework for the language.

            ````
            </details>

            """.ReplaceLineEndings("\n"), _box.Read(".mutate/suggested-tests.md").ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Fails_only_when_every_request_failed()
    {
        await ReportAsync("csharp", Mutant(1, MutantStatus.Survived), Mutant(2, MutantStatus.Survived, line: 4));
        _reply = prompt => prompt.User.Contains("line 4", StringComparison.Ordinal) ? Task.FromResult("EQUIVALENT: same") : throw new OperationCanceledException("timed out");
        (int exit, string output, _) = await RunAsync();
        Assert.Equal(0, exit);
        Assert.Contains("#1     Shop.cs:3  rel.lt-to-le: failed: timed out\n", output, StringComparison.Ordinal);

        _reply = _ => Task.FromResult("");
        (exit, output, _) = await RunAsync();
        Assert.Equal(1, exit);
        Assert.Contains("0 test(s) proposed, 0 mutant(s) look equivalent, 2 failed.", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task At_most_four_requests_run_at_once()
    {
        await ReportAsync("csharp", [.. Enumerable.Range(1, 6).Select(i => Mutant(i, MutantStatus.Survived))]);
        int running = 0, most = 0;
        var full = new TaskCompletionSource();
        _reply = async _ =>
        {
            lock (_models)
            {
                most = Math.Max(most, ++running);
                if (running == 4)
                {
                    full.TrySetResult();
                }
            }

            await full.Task.ConfigureAwait(false);
            await Task.Delay(1).ConfigureAwait(false);
            lock (_models)
            {
                running--;
            }

            return "EQUIVALENT: same";
        };

        await RunAsync();

        (most, _prompts.Count).ShouldBe((4, 6));
    }

    [Theory]
    [InlineData("Nope")]
    [InlineData("0")]
    [InlineData("1.5")]
    public async Task A_bad_maximum_is_a_usage_error(string value)
    {
        await ReportAsync("csharp", Mutant(1, MutantStatus.Survived));

        Assert.Equal((2, "", $"--max-suggestions needs a whole number of 1 or more, not '{value}'.\n"), await RunAsync("--max-suggestions", value));
    }

    [Fact]
    public async Task Says_when_there_is_nothing_to_suggest()
    {
        await ReportAsync("csharp", Mutant(1, MutantStatus.Killed), Mutant(2, MutantStatus.Survived));

        Assert.Equal((0, "None of those mutants survived or went uncovered: nothing to suggest.\n", ""), await RunAsync("--mutant", "1"));
        Assert.Equal((0, "No surviving or uncovered mutants in the report: nothing to suggest.\n", ""), await RunAsync("--file", "Other.cs"));
        Assert.Empty(_models);
    }

    [Fact]
    public void Candidates_are_survivors_first_then_by_project_file_line_and_id()
    {
        MutationReport report = Report(
            ("B", [Mutant(1, MutantStatus.Survived, file: "x.cs")]),
            ("A",
            [
                Mutant(2, MutantStatus.Survived, file: "y.cs"), Mutant(3, MutantStatus.NoCoverage, file: "x.cs", line: 1), Mutant(5, MutantStatus.Survived, file: "x.cs", line: 9),
                Mutant(6, MutantStatus.Survived, file: "x.cs"), Mutant(4, MutantStatus.Survived, file: "x.cs"), Mutant(7, MutantStatus.Timeout, file: "x.cs"),
            ]));

        int[] Ids(string[] globs, params string[] ids) =>
            [.. TestSuggestions.Candidates(report, [.. globs.Select(g => new Glob(g))], new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase)).Select(r => r.Mutant.Id)];

        Assert.Equal([4, 6, 5, 2, 1, 3], Ids([]));
        Assert.Equal([4, 6, 5, 1, 3], Ids(["x.cs"]));
        Assert.Equal([1], Ids(["B/x.cs"]));
        Assert.Equal([2, 1], Ids(["y.cs", "B/*"]));
        Assert.Equal([2, 3], Ids([], "3", new MutantKey(2).ToString().ToUpperInvariant()));
    }

    [Fact]
    public void A_prompt_shows_the_source_with_the_mutated_lines_marked_and_an_example_test()
    {
        _box.Write("src/Shop.cs", "one\ntwo\nthree\nfour\n");
        string test = _box.Write("tests/ShopTests.cs", "test one\ntest two\n");
        var mutant = new Mutant
        {
            Id = 1,
            Key = new MutantKey(1),
            MutatorId = "block.remove",
            Description = "{} to empty",
            FilePath = "Shop.cs",
            Location = new SourceLocation(2, 3, 3, 4, 0, 5),
            OriginalText = "```",
            ReplacementText = "",
            Status = MutantStatus.NoCoverage,
            CoveringTests = 0,
        };

        TestSuggestionPrompt prompt = TestSuggestions.BuildPrompt(Row(mutant), _box.PathOf("src"), test);

        Assert.Same(TestSuggestions.SystemPrompt, prompt.System);
        Assert.Equal("""
            Language: csharp
            Project: Shop
            File: Shop.cs, line 2, column 3
            Status: no coverage (no test runs this code), 0 test(s) run this code
            Mutator: block.remove: {} to empty

            Original code:
            ````
            ```
            ````
            Mutated code:
            ```

            ```
            Source of Shop.cs (lines 1-4; the mutated line is marked with >>):
            ```
                  1  one
            >>    2  two
            >>    3  three
                  4  four
            ```
            Example test file ../tests/ShopTests.cs:
            ```
            test one
            test two
            ```

            """.ReplaceLineEndings("\n"), prompt.User.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData(400, 200, 1, 400)]
    [InlineData(401, 200, 140, 260)]
    [InlineData(401, 10, 1, 70)]
    [InlineData(401, 390, 330, 401)]
    public void Long_files_are_cut_to_a_window_around_the_mutant(int lines, int line, int first, int last)
    {
        _box.Write("Shop.cs", string.Join('\n', Enumerable.Range(1, lines).Select(i => $"line{i};")));

        string prompt = TestSuggestions.BuildPrompt(Row(Mutant(1, MutantStatus.Survived, line: line)), _box.Root, null).User.ReplaceLineEndings("\n");

        Assert.Contains($"Source of Shop.cs (lines {first}-{last}; the", prompt, StringComparison.Ordinal);
        Assert.Contains($"line{first};", prompt, StringComparison.Ordinal);
        Assert.Contains($"line{last};", prompt, StringComparison.Ordinal);
        Assert.Contains($">>{line,5}  line{line};", prompt, StringComparison.Ordinal);
        Assert.Equal(last - first + 1, prompt.Split("\n").Count(l => l.EndsWith(';')));
    }

    [Theory]
    [InlineData(250, "")]
    [InlineData(251, " (first 250 of 251 lines)")]
    public void Long_example_tests_are_cut(int lines, string note)
    {
        string test = _box.Write("ShopTests.cs", string.Join('\n', Enumerable.Range(1, lines).Select(i => $"line{i};")));

        string prompt = TestSuggestions.BuildPrompt(Row(Mutant(1, MutantStatus.Survived)), _box.Root, test).User;

        Assert.Contains($"Example test file ShopTests.cs{note}:", prompt, StringComparison.Ordinal);
        Assert.Contains("line250;", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("line251;", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Paths_in_the_report_start_from_the_folder_above_the_output()
    {
        string file = _box.Write("src/Shop.csproj");
        ReportProject At(string path) => new("Shop", path, "csharp", null, [], []);

        Assert.Equal(_box.PathOf("src"), TestSuggestions.SourceDirectory(At(file), "nowhere"));
        Assert.Equal(_box.PathOf("src"), TestSuggestions.SourceDirectory(At(Path.Combine("src", "Shop.csproj")), _box.Root));
        Assert.Equal(_box.PathOf("src"), TestSuggestions.SourceDirectory(At("src"), _box.Root));
        Assert.Null(TestSuggestions.SourceDirectory(At("gone"), _box.Root));
    }

    [Fact]
    public async Task A_report_from_another_folder_is_read_from_there()
    {
        _box.Write("src/Shop/Shop.cs", "one\ntwo\nthree\n");
        await ReportAsync("csharp", Mutant(1, MutantStatus.Survived));
        string report = _box.Read(".mutate/mutate-report.json").Replace(JsonEncodedText.Encode(_box.PathOf("src", "Shop", "Shop.csproj")).ToString(), "src/Shop/Shop.csproj", StringComparison.Ordinal);
        _box.Write("elsewhere/out/report.json", report);
        _box.Write("elsewhere/src/Shop/Shop.csproj");
        _box.Write("elsewhere/src/Shop/Shop.cs", "\n\nfrom elsewhere\n");
        _reply = _ => Task.FromResult("EQUIVALENT: same");

        await RunAsync("--report", "elsewhere/out/report.json");

        Assert.Contains("from elsewhere", Assert.Single(_prompts).User, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_the_project_the_prompt_has_the_change_only()
    {
        await ReportAsync("csharp", Mutant(1, MutantStatus.Survived));
        File.Delete(_box.PathOf("src", "Shop", "Shop.csproj"));
        _reply = _ => Task.FromResult("EQUIVALENT: same");

        Assert.Equal(0, (await RunAsync()).Exit);

        Assert.DoesNotContain("Source of", Assert.Single(_prompts).User, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ctrl_C_ends_the_requests()
    {
        await ReportAsync("csharp", Mutant(1, MutantStatus.Survived));
        using var stop = new CancellationTokenSource();
        _reply = _ =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        };
        using var error = new StringWriter();

        int exit = await CliApp.RunAsync(["report", "suggest-tests"], "mutate", TextWriter.Null, error, _box.Host, stop.Token);

        Assert.Equal((1, "Cancelled." + Environment.NewLine), (exit, error.ToString()));
        Assert.False(File.Exists(_box.PathOf(".mutate", "suggested-tests.md")));
    }

    [Fact]
    public async Task Ctrl_C_is_a_cancellation_when_another_request_fails_too()
    {
        await ReportAsync("csharp", Mutant(1, MutantStatus.Survived));
        using var stop = new CancellationTokenSource();
        _reply = _ =>
        {
            stop.Cancel();
            throw new InvalidOperationException("connection closed");
        };
        using var error = new StringWriter();

        int exit = await CliApp.RunAsync(["report", "suggest-tests"], "mutate", TextWriter.Null, error, _box.Host, stop.Token);

        Assert.Equal((1, "Cancelled." + Environment.NewLine), (exit, error.ToString()));
    }

    [Theory]
    [InlineData("class Abc {}", "Abc")]
    [InlineData("class Zyx1_9 {} struct  \n AZaz09_(int a)", "Zyx1_9 AZaz09_")]
    [InlineData("class Orders<T>", "Orders")]
    [InlineData("class CAT", "CAT")]
    [InlineData("classAbc")]
    [InlineData("class Aé.Bcd")]
    [InlineData("subclass Order")]
    [InlineData("class.Order")]
    [InlineData("class Ab")]
    [InlineData("class A.b.c")]
    [InlineData("class abc")]
    [InlineData("class {Abc}")]
    public void Declared_names_have_a_capital_and_at_least_three_characters(string source, string names = "") =>
        Assert.Equal(names, string.Join(' ', TestSuggestions.DeclaredNames(source)));

    [Fact]
    public void Test_files_that_say_nothing_or_cannot_be_read_do_not_end_the_search()
    {
        _box.Write("repo/.git/HEAD");
        _box.Write("repo/src/Basket.cs", "class Basket;");
        _box.Write("repo/tests/a.cs", "Nothing");
        _box.Write("repo/tests/b.cs", "Basket" + new string(' ', 512 * 1024));
        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(_box.PathOf("repo", "tests", "c.cs"), "gone"); // on Windows links need a right of their own
        }

        _box.Write("repo/tests/d.cs", "Basket Basket");
        _box.Write("repo/tests/e.cs", "Basket Basket Basket");

        Assert.Equal("tests/e.cs", TestFileFor("Basket.cs"));
    }

    [Fact]
    public void Files_and_folders_come_in_the_order_of_their_names()
    {
        // Windows would list the capitals between the others.
        foreach (char name in "hcFaEbDg")
        {
            _box.Write($"repo/{name}/{name}.cs");
            _box.Write($"repo/file-{name}.cs");
        }

        Assert.Equal("file-D file-E file-F file-a file-b file-c file-g file-h D E F a b c g h", string.Join(' ', TestSuggestions.EnumerateFiles(_box.PathOf("repo")).Select(Path.GetFileNameWithoutExtension)));
    }

    private string? TestFileFor(string file)
    {
        string? found = TestSuggestions.FindTestFile(_box.PathOf("repo", "src"), file);
        return found is null ? null : Path.GetRelativePath(_box.PathOf("repo"), found).Replace('\\', '/');
    }

    [Fact]
    public void The_best_test_file_is_close_then_named_alike_then_mentions_most()
    {
        _box.Write("repo/.git", "gitdir: elsewhere");
        _box.Write("repo/src/Basket.cs", "class Basket;\nenum KindOf;\nclass ab;\nclass Ab;");
        Assert.Null(TestFileFor("Basket.cs"));

        _box.Write("repo/other/Test1.cs", "KindOf");
        Assert.Equal("other/Test1.cs", TestFileFor("Basket.cs"));
        _box.Write("repo/other/Test2.cs", "KindOf Basket");
        Assert.Equal("other/Test2.cs", TestFileFor("Basket.cs"));
        // As good as the last: the first one stays.
        _box.Write("repo/other/Test3.cs", "KindOf Basket");
        Assert.Equal("other/Test2.cs", TestFileFor("Basket.cs"));
        _box.Write("repo/other/BasketTests.cs", "Basket");
        Assert.Equal("other/BasketTests.cs", TestFileFor("Basket.cs"));
        _box.Write("repo/src/deep/Specs.cs", "Basket");
        Assert.Equal("src/deep/Specs.cs", TestFileFor("Basket.cs"));
        Assert.Equal("src/deep/Specs.cs", TestFileFor("Basket.cs"));
        Assert.Null(TestFileFor(".cs"));
    }

    [Theory]
    [InlineData("tests/a.cs", "Basketball MyBasket _Basket Basket_ Basket1")]
    [InlineData("tests/a.cs", "class ab; class Ab; basket")]
    [InlineData("tests/a.txt", "Basket")]
    [InlineData("other/a.cs", "Basket")]
    [InlineData("bin/test.cs", "Basket")]
    [InlineData("OBJ/test.cs", "Basket")]
    [InlineData("node_modules/test.cs", "Basket")]
    [InlineData("target/test.cs", "Basket")]
    [InlineData("dist/test.cs", "Basket")]
    [InlineData("build/test.cs", "Basket")]
    [InlineData("out/test.cs", "Basket")]
    [InlineData("__pycache__/test.cs", "Basket")]
    [InlineData(".venv/test.cs", "Basket")]
    [InlineData("venv/test.cs", "Basket")]
    [InlineData("vendor/test.cs", "Basket")]
    [InlineData("packages/test.cs", "Basket")]
    [InlineData(".vs/test.cs", "Basket")]
    [InlineData(".idea/test.cs", "Basket")]
    [InlineData(".mutate/test.cs", "Basket")]
    [InlineData(".git/test.cs", "Basket")]
    public void Files_that_are_no_tests_of_the_source_are_passed_over(string file, string text)
    {
        _box.Write("repo/.git/HEAD");
        _box.Write("repo/src/Basket.cs", "class Basket;\nclass Ab;");
        _box.Write("repo/" + file, text);

        Assert.Null(TestFileFor("Basket.cs"));
    }

    [Theory]
    [InlineData("Basket")]
    [InlineData("(Basket)")]
    [InlineData("MyBasket.Basket")]
    [InlineData("Basketball, Basket")]
    public void A_whole_word_is_a_mention(string text)
    {
        _box.Write("repo/.git/HEAD");
        _box.Write("repo/tests/a.cs", text);

        // The source itself may be gone: its file name is still known.
        Assert.Equal("tests/a.cs", TestFileFor("Basket.cs"));
    }

    [Theory]
    [InlineData("class")]
    [InlineData("struct")]
    [InlineData("record")]
    [InlineData("interface")]
    [InlineData("enum")]
    [InlineData("type")]
    [InlineData("module")]
    [InlineData("object")]
    [InlineData("trait")]
    [InlineData("impl")]
    public void Declared_types_count_as_names_of_the_source(string keyword)
    {
        _box.Write("repo/.git/HEAD");
        _box.Write("repo/src/x.rs", $"{keyword}  Abc");
        _box.Write("repo/tests/a.rs", "Abc");

        Assert.Equal("tests/a.rs", TestFileFor("x.rs"));
    }

    [Theory]
    [InlineData(".js", ".mjs", ".cjs", ".jsx", ".ts", ".mts", ".cts", ".tsx")]
    public void JavaScript_and_TypeScript_tests_go_together(params string[] extensions)
    {
        _box.Write("repo/.git/HEAD");
        foreach (string test in extensions)
        {
            string file = _box.Write("repo/tests/basket" + test.ToUpperInvariant(), "basket");
            foreach (string source in extensions)
            {
                Assert.Equal("tests/basket" + test.ToUpperInvariant(), TestFileFor("basket" + source));
            }

            Assert.Null(TestFileFor("basket.cs"));
            File.Delete(file);
        }
    }

    [Fact]
    public void Huge_missing_and_too_many_files_are_passed_over()
    {
        _box.Write("repo/.git/HEAD");
        _box.Write("repo/tests/a.cs", "Basket" + new string(' ', (512 * 1024) - 5));
        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(_box.PathOf("repo", "tests", "b.cs"), _box.PathOf("gone"));
        }

        Assert.Null(TestFileFor("Basket.cs"));

        _box.Write("repo/tests/a.cs", "Basket" + new string(' ', (512 * 1024) - 6));
        Assert.Equal("tests/a.cs", TestFileFor("Basket.cs"));
        Assert.Null(TestSuggestions.FindTestFile(_box.PathOf("repo", "src"), "Basket.cs", maxFiles: 0));
        Assert.NotNull(TestSuggestions.FindTestFile(_box.PathOf("repo", "src"), "Basket.cs", maxFiles: 1));
    }

    [Fact]
    public void Files_come_in_order_and_a_folder_that_disappears_is_passed_over()
    {
        foreach (string file in (string[])["b.cs", "a.cs", "two/c.cs", "one/d.cs", "one/deep/e.cs", "three/f.cs"])
        {
            _box.Write("repo/" + file);
        }

        var seen = new List<string>();
        foreach (string file in TestSuggestions.EnumerateFiles(_box.PathOf("repo")))
        {
            seen.Add(Path.GetRelativePath(_box.PathOf("repo"), file).Replace('\\', '/'));
            if (seen.Count == 3)
            {
                Directory.Delete(_box.PathOf("repo", "three"), recursive: true);
            }
        }

        Assert.Equal(["a.cs", "b.cs", "one/d.cs", "one/deep/e.cs", "two/c.cs"], seen);
    }

    [Fact]
    public void The_repository_is_the_nearest_folder_with_git_or_the_parent()
    {
        Directory.CreateDirectory(_box.PathOf("repo", "src", "Shop"));
        Assert.Equal(_box.PathOf("repo", "src"), TestSuggestions.RepositoryRoot(_box.PathOf("repo", "src", "Shop")));
        Directory.CreateDirectory(_box.PathOf("repo", ".git"));
        Assert.Equal(_box.PathOf("repo"), TestSuggestions.RepositoryRoot(_box.PathOf("repo", "src", "Shop")));
        // A worktree has a file.
        _box.Write("repo/src/Shop/.git");
        Assert.Equal(_box.PathOf("repo", "src", "Shop"), TestSuggestions.RepositoryRoot(_box.PathOf("repo", "src", "Shop")));
        string root = Path.GetPathRoot(_box.Root)!;
        Assert.Equal(root, TestSuggestions.RepositoryRoot(root));
    }

    [Theory]
    [InlineData("", "error", "the model's reply was empty", null)]
    [InlineData(" No idea. ", "error", "the model's reply had no code block: No idea.", null)]
    [InlineData("EQUIVALENT: same", "equivalent", "same", null)]
    [InlineData("EQUIVALENT: same\n```\nx\n```", "equivalent", "same\n```\nx\n```", null)]
    [InlineData("Why.\n```cs\nx EQUIVALENT: y  \n```\nmore", "test", "Why.", "x EQUIVALENT: y")]
    [InlineData("```\nx\ny", "test", "", "x\ny")]
    [InlineData("```\n// not the end: ```\ny\n``` \nBye", "test", "", "// not the end: ```\ny")]
    [InlineData("Why. ```x", "test", "Why.", "")]
    [InlineData("```\n```", "test", "", "")]
    [InlineData("```\nEQUIVALENT: no\n```", "test", "", "EQUIVALENT: no")]
    [InlineData("EQUIVALENT: not EQUIVALENT: twice", "equivalent", "not EQUIVALENT: twice", null)]
    public void A_reply_is_a_test_an_equivalent_mutant_or_an_error(string reply, string verdict, string explanation, string? code)
    {
        RunRecord.SurvivorRow row = Row(Mutant(1));

        Assert.Equal(new TestSuggestion(row, verdict, explanation, code, "t.cs"), TestSuggestions.Parse(row, reply, "t.cs"));
    }

    [Fact]
    public void A_long_reply_without_code_is_cut()
    {
        string exact = new('x', 200);

        Assert.Equal("the model's reply had no code block: " + exact, TestSuggestions.Parse(Row(Mutant(1)), exact, null).Explanation);
        Assert.Equal("the model's reply had no code block: " + exact + "...", TestSuggestions.Parse(Row(Mutant(1)), exact + "y", null).Explanation);
    }

    [Theory]
    [InlineData("csharp", "csharp")]
    [InlineData("fsharp", "fsharp")]
    [InlineData("javascript", "ts")]
    [InlineData("rust", "rust")]
    [InlineData("go", "go")]
    [InlineData("python", "python")]
    [InlineData("java", "java")]
    [InlineData("c", "c")]
    [InlineData("cpp", "cpp")]
    [InlineData("assembly", "asm")]
    [InlineData("php", "php")]
    [InlineData("other", "")]
    public void Code_blocks_name_the_language(string language, string info)
    {
        var suggestion = new TestSuggestion(Row(Mutant(1), language), "test", "", "x", null);

        TestSuggestions.Markdown([suggestion], "m", dryRun: false, _box.Root).ReplaceLineEndings("\n").ShouldEndWith($"\n\n```{info}\nx\n```\n", Case.Sensitive);
    }

    [Fact]
    public async Task A_model_that_is_not_installed_ends_the_command()
    {
        _box.Write("components/core", "Add {0}.");

        Assert.Equal((1, "", "This install of mutate.net has no test suggestions (component 'tool-suggest-tests'). Add tool-suggest-tests.\n"), await RunAsync());
    }
}

/// <summary><see cref="ClaudeTestSuggester"/> over the official client, whose requests end in a handler instead of the network.</summary>
public sealed class ClaudeTestSuggesterTests
{
    private string? _request;
    private string? _betas;

    private ClaudeTestSuggester Create(HttpStatusCode status, string response) => new("some-model", new AnthropicClient
    {
        ApiKey = "key",
        BaseUrl = "https://claude.invalid",
        MaxRetries = 0,
        HttpClient = new HttpClient(new Handler(async request =>
        {
            _request = await request.Content!.ReadAsStringAsync();
            _betas = string.Join(',', request.Headers.GetValues("anthropic-beta"));
            return new HttpResponseMessage(status) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        })),
    });

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request);
    }

    private static string Message(string stopReason, params string[] texts) => JsonSerializer.Serialize(new
    {
        id = "msg_1",
        type = "message",
        role = "assistant",
        model = "some-model",
        stop_reason = stopReason,
        stop_sequence = (string?)null,
        content = texts.Select(t => new { type = "text", text = t, citations = (object?)null }),
        usage = new { input_tokens = 1, output_tokens = 1 },
    });

    private static Task<string> AskAsync(ClaudeTestSuggester suggester) =>
        suggester.SuggestAsync(new TestSuggestionPrompt("be brief", "kill it"), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Sends_the_prompt_and_joins_the_text_of_the_reply()
    {
        using ClaudeTestSuggester suggester = Create(HttpStatusCode.OK, Message("end_turn", "one", " two"));

        Assert.Equal("one two", await AskAsync(suggester));

        Assert.Equal("some-model", suggester.Model);
        JsonElement request = JsonElement.Parse(_request!);
        Assert.Equal(("some-model", 16000, "be brief"), (request.GetProperty("model").GetString(), request.GetProperty("max_tokens").GetInt32(), request.GetProperty("system").GetString()));
        Assert.Equal("""[{"role":"user","content":"kill it"}]""", request.GetProperty("messages").ToString());
        Assert.Equal("medium", request.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal("default", request.GetProperty("fallbacks").GetString());
        Assert.Contains("server-side-fallback-2026-07-01", _betas, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refusal_is_no_answer()
    {
        using ClaudeTestSuggester suggester = Create(HttpStatusCode.OK, Message("refusal"));

        Assert.Equal("the model declined to answer", (await Assert.ThrowsAsync<TestSuggestionException>(() => AskAsync(suggester))).Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "the Claude API refused the credentials. Set ANTHROPIC_API_KEY, or sign in with 'ant auth login'.")]
    [InlineData(HttpStatusCode.NotFound, "the Claude API does not know that model. Pass a model id with --model.")]
    [InlineData(HttpStatusCode.TooManyRequests, "the Claude API is rate limiting the requests; try again later or lower --max-suggestions.")]
    [InlineData(HttpStatusCode.InternalServerError, "the Claude API returned an error: ")]
    public async Task Failures_say_what_to_do(HttpStatusCode status, string message)
    {
        using ClaudeTestSuggester suggester = Create(status, """{"type":"error","error":{"type":"x","message":"y"}}""");

        Exception error = await Assert.ThrowsAnyAsync<Exception>(() => AskAsync(suggester));

        Assert.StartsWith(message, ClaudeTestSuggester.Explain(error), StringComparison.Ordinal);
        Assert.Equal(status == HttpStatusCode.InternalServerError, ClaudeTestSuggester.Explain(error) != message);
    }

    [Fact]
    public void Other_failures_carry_their_message()
    {
        Assert.Equal("declined", ClaudeTestSuggester.Explain(new TestSuggestionException("declined")));
        Assert.Equal("the request failed: no key", ClaudeTestSuggester.Explain(new AnthropicInvalidDataException("no key")));
        Assert.Equal("the Claude API could not be reached: offline", ClaudeTestSuggester.Explain(new HttpRequestException("offline")));
        Assert.Equal("else", ClaudeTestSuggester.Explain(new InvalidOperationException("else")));
    }
}

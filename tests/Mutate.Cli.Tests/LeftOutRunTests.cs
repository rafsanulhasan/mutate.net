using System.Text.Json;
using MutateNet.Core;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>What a run does about mutants that its code and settings leave out, or weigh more or less: verdicts, output and exit codes.</summary>
public sealed class LeftOutRunTests : IDisposable
{
    private readonly CliSandbox _cli = new();

    public LeftOutRunTests()
    {
        _cli.WriteShop();
        _cli.Write(".editorconfig", "root = true\n");
        _cli.Runner.Coverage = () => new CoverageResult([Test("ShopTests.Compares", [.. Enumerable.Range(1, 100)])], []);
        _cli.Runner.Verdict = (_, _) => new MutantRunResult(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(3));
        Mutants(() => [Mutant(1, line: 3), Mutant(2, line: 4, mutator: "arith.plus-to-minus", original: "a + b", replacement: "a - b"), Mutant(3, line: 5)]);
        Source("class Shop\n{\n    a\n    b\n    c\n}\n");
    }

    public void Dispose() => _cli.Dispose();

    private void Mutants(Func<Mutant[]> mutants) => _cli.Module.Build = request => Result(request, "csharp", mutants());

    private void Source(string text) => _cli.Write("src/Shop/Shop.cs", text);

    private void Levels(string lines) => _cli.Write(".editorconfig", "root = true\n[*.cs]\n" + lines);

    private Task<(int Exit, string Output, string Error)> RunAsync(params string[] args) =>
        _cli.RunAsync(["--project", "src/Shop/Shop.csproj", "--concurrency", "1", "--reporter", "json", .. args]);

    private JsonElement Report() => JsonElement.Parse(_cli.Read(".mutate/mutate-report.json"));

    private int[] Tested() => [.. _cli.Runner.Runs.Select(r => r.Mutant).Distinct().Order()];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Mutants_left_out_are_not_tested_and_stay_in_the_report_outside_the_score(bool solution)
    {
        Source("class Shop\n{\n    a // mutate-disable-line -- nobody reads it\n    b\n    c\n}\n");
        Levels("mutate_mutator.arith.severity = none\n");
        if (solution)
        {
            _cli.Write("tests/Shop.Tests/bin/Shop.dll");
            _cli.Host = _cli.Host with { BuildSolution = (_, _, _, _) => Task.FromResult((0, "")), BuiltTargetPath = (project, _, _) => Task.FromResult<string?>(CliSandbox.ApplicationOf(project)) };
            _cli.Write("Shop.slnx", """<Solution><Project Path="src/Shop/Shop.csproj" /><Project Path="tests/Shop.Tests/Shop.Tests.csproj" /></Solution>""");
        }

        (int exit, _, string error) = solution ? await _cli.RunAsync("--solution", "Shop.slnx", "--concurrency", "1", "--reporter", "json") : await RunAsync();

        string[] mutants = [.. Report().GetProperty("projects")[0].GetProperty("files")[0].GetProperty("mutants").EnumerateArray()
            .Select(m => $"{m.GetProperty("id")} {m.GetProperty("status")} {(m.TryGetProperty("statusReason", out JsonElement reason) ? reason.GetString() : "")}".TrimEnd())];
        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Success, "")),
            () => Tested().ShouldBe([3]),
            () => mutants.ShouldBe(
            [
                "1 Ignored Left out by mutate-disable-line (Shop.cs:3): nobody reads it",
                "2 Ignored Left out by .editorconfig (../../.editorconfig:3).",
                "3 Survived",
            ]),
            () => Report().GetProperty("score").GetProperty("total").GetInt32().ShouldBe(1));
    }

    [Theory]
    [InlineData("    a // mutate-disable-line arit.*", "src/Shop/Shop.cs:3: there is no mutator 'arit.*'. Did you mean 'arith.*'? Run 'list-mutators' to see them all.\n")]
    [InlineData("    a // #START MUTATE_DISABLE_LINES", "src/Shop/Shop.cs:3: the #START MUTATE_DISABLE_LINES that starts here has no end: #END MUTATE_DISABLE_LINES is missing.\n")]
    public async Task An_unknown_name_or_an_open_block_stops_the_run_before_the_first_test(string line, string message)
    {
        Source($"class Shop\n{{\n{line}\n}}\n");

        (int exit, _, string error) = await RunAsync();

        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.UsageError, message)),
            () => Tested().ShouldBeEmpty(),
            () => File.Exists(_cli.PathOf(".mutate", "mutate-report.json")).ShouldBeFalse());
    }

    [Fact]
    public async Task An_unknown_name_in_editorconfig_stops_the_run_and_a_name_of_another_language_does_not()
    {
        Levels("mutate_mutator.arit.severity = none\nmutate_mutator.membership.severity = none\n");

        (int exit, _, string error) = await RunAsync();

        (exit, error).ShouldBe((CliApp.UsageError, ".editorconfig:3: there is no mutator 'arit'. Did you mean 'arith'? Run 'list-mutators' to see them all.\n"));
    }

    [Fact]
    public async Task A_warning_does_not_stop_the_run()
    {
        _cli.Module.Build = request => Result(request, "csharp", Mutant(1)) with { ExclusionProblems = [new ExclusionProblem("Own.cs", 7, "there is no such type", IsError: false)] };

        (int exit, _, string error) = await RunAsync();

        (exit, error).ShouldBe((CliApp.Success, "warning: src/Shop/Own.cs:7: there is no such type\n"));
    }

    [Fact]
    public async Task Severities_change_the_exit_code_and_what_is_shown()
    {
        Levels("mutate_mutator.arith.severity = error\nmutate_mutator.rel.severity = silent\n");
        (int exit, string output, string error) = await RunAsync();
        (int below, _, _) = await RunAsync("--break-at", "50", "--force");

        Levels("mutate_mutator.arith.severity = suggestion\nmutate_mutator.rel.severity = silent\n");
        (int suggestion, string suggested, _) = await RunAsync("--fail-on-survivors", "--force");

        Levels("mutate_mutator.arith.severity = suggestion\n");
        (int warning, _, string warned) = await RunAsync("--fail-on-survivors", "--force");

        Assert.Multiple(
            () => exit.ShouldBe(CliApp.SurvivorsFound),
            () => error.ShouldBe("1 mutant(s) survived that .editorconfig makes an error. Exiting with code 5.\n"),
            () => output.ShouldContain("Survived:\n  Shop.cs:4  a + b -> a - b  (arith.plus-to-minus) [error]\n\n"),
            () => below.ShouldBe(CliApp.ScoreBelowBreak),
            () => suggestion.ShouldBe(CliApp.Success),
            () => suggested.ShouldContain("(arith.plus-to-minus) [suggestion]\n"),
            () => warning.ShouldBe(CliApp.SurvivorsFound),
            () => warned.ShouldStartWith("2 mutant(s) survived and --fail-on-survivors is set."));
    }

    [Fact]
    public async Task The_report_files_and_the_json_summary_name_the_severity()
    {
        Levels("mutate_mutator.arith.severity = error\nmutate_mutator.rel.severity = silent\n");

        (_, string output, _) = await RunAsync("--format", "json", "--reporter", "json,html,markdown,toon");

        JsonElement[] survivors = [.. JsonElement.Parse(output).GetProperty("survivors").EnumerateArray()];
        Assert.Multiple(
            () => survivors.ShouldHaveSingleItem().GetProperty("severity").GetString().ShouldBe("Error"),
            () => Report().GetProperty("projects")[0].GetProperty("files")[0].GetProperty("mutants").EnumerateArray().Select(m => m.GetProperty("severity").GetString()).ShouldBe(["Silent", "Error", "Silent"]),
            () => _cli.Read(".mutate/mutate-report.html").ShouldContain("silent in .editorconfig"),
            () => _cli.Read(".mutate/mutate-report.md").ShouldContain("| arith.plus-to-minus [error] |"),
            () => _cli.Read(".mutate/mutate-report.md").ShouldContain("| rel.lt-to-le [silent] |"),
            () => _cli.Read(".mutate/mutate-report.toon").ShouldContain("severity"));
    }

    [Fact]
    public async Task GitHub_gets_errors_notices_and_nothing_silent()
    {
        _cli.Variables["GITHUB_ACTIONS"] = "true";
        Mutants(() => [Mutant(1), Mutant(2, mutator: "arith.plus-to-minus"), Mutant(3, mutator: "bool.not"), Mutant(4, mutator: "string.to-empty")]);
        Levels("mutate_mutator.arith.severity = error\nmutate_mutator.rel.severity = silent\nmutate_mutator.bool.severity = suggestion\n");

        (_, string output, _) = await RunAsync("--reporter", "github");

        string summary = _cli.Read(".mutate/mutate-github-summary.md");
        Assert.Multiple(
            () => output.Split('\n').Where(l => l.StartsWith("::", StringComparison.Ordinal)).Select(l => l[..l.IndexOf(' ', StringComparison.Ordinal)]).ShouldBe(["::error", "::notice", "::warning"]),
            () => summary.ShouldNotContain("rel.lt-to-le"),
            () => summary.ShouldContain("bool.not [suggestion]"));
    }

    [Fact]
    public async Task Once_nothing_leaves_a_mutant_out_it_is_tested_again()
    {
        _cli.Runner.Coverage = () => new CoverageResult([Test("ShopTests.Compares", [.. Enumerable.Range(1, 100)]) with { Fingerprint = "f" }], []);
        await RunAsync();
        Source("class Shop\n{\n    a // mutate-disable-line\n    b\n    c\n}\n");
        await RunAsync();
        _cli.Runner.Runs.Clear();
        Source("class Shop\n{\n    a\n    b\n    c\n}\n");

        await RunAsync();

        Tested().ShouldBe([1]);
    }

    [Theory]
    [InlineData(new[] { "Shop.cs:3" }, new[] { 1 })]
    [InlineData(new[] { "Shop.cs:4-5" }, new[] { 2, 3 })]
    [InlineData(new[] { "Shop.cs:3", "Shop.cs:5-9" }, new[] { 1, 3 })]
    [InlineData(new[] { "Shop.cs", "Shop.cs:5" }, new[] { 1, 2, 3 })]
    [InlineData(new[] { "!Shop.cs:4" }, new[] { 1, 3 })]
    [InlineData(new[] { "*.cs:3-4", "!Shop.cs:4" }, new[] { 1 })]
    public async Task Lines_limit_the_run_to_the_mutants_that_start_in_them(string[] patterns, int[] tested)
    {
        (int exit, _, string error) = await RunAsync([.. patterns.SelectMany(p => (string[])["--mutate", p])]);

        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Success, "")),
            () => Tested().ShouldBe(tested),
            () => Report().GetProperty("score").GetProperty("total").GetInt32().ShouldBe(tested.Length),
            // The hosts count hits by the ids in the assembly, which has all three.
            () => _cli.RunnerOptions.ShouldAllBe(o => o.MutantCount == 3));
    }

    [Theory]
    [InlineData("Shop.cs:20-30", "--mutate: Shop.cs:20-30: the file has only 6 lines.\n")]
    [InlineData("Shop.cs:5-3", "--mutate Shop.cs:5-3: lines start at 1, and the first comes before the last.\n")]
    [InlineData("Shop.cs:0", "--mutate Shop.cs:0: lines start at 1, and the first comes before the last.\n")]
    [InlineData("Shop.cs:3:4-5:6", "--mutate Shop.cs:3:4-5:6: give lines without columns, such as Shop.cs:3-5.\n")]
    [InlineData("Shop.cs:3:4", "--mutate Shop.cs:3:4: give lines without columns, such as Shop.cs:3.\n")]
    public async Task Lines_that_cannot_be_are_a_usage_error(string pattern, string message)
    {
        (int exit, _, string error) = await RunAsync("--mutate", pattern);

        (exit, error).ShouldBe((CliApp.UsageError, message));
    }

    [Fact]
    public async Task Methods_to_ignore_come_from_the_settings_and_the_command_line()
    {
        _cli.Write("mutate.json", """{ "ignoreMethods": ["*Log*"], "mutate": ["Shop.cs:3-4"] }""");

        (int exit, _, string error) = await RunAsync("--ignore-method", "Console.Write*");

        MutationFilter filter = _cli.Module.Requests.ShouldHaveSingleItem().Filter;
        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Success, "")),
            () => filter.IgnoreMethods.ShouldBe(["*Log*", "Console.Write*"]),
            () => filter.IncludeLines.ShouldBe([new FileLines("Shop.cs", 3, 4)]),
            () => Tested().ShouldBe([1, 2]));
    }
}

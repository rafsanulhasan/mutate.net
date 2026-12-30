using System.Text.Json;
using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.Cli.Tests;

/// <summary>Output for agents and CI: --format json, exit codes, the github reporter and the report commands.</summary>
public sealed class AgentOutputTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-agentout-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A test host may still hold a file for a moment.
        }
    }

    private static Mutant M(int id, int line, MutantStatus status, string file = "Calc.cs", string original = "a < b", string replacement = "a <= b") => new()
    {
        Id = id,
        Key = new MutantKey((ulong)id),
        MutatorId = "rel.lt-to-le",
        Description = "< to <=",
        FilePath = file,
        Location = new SourceLocation(line, 5, line, 10, 0, 5),
        OriginalText = original,
        ReplacementText = replacement,
        Status = status,
        CoveringTests = 2,
        KillingTest = status == MutantStatus.Killed ? "CalcTests.Compares" : null,
    };

    private static MutationReport Report(MutationThresholds? thresholds, params Mutant[] mutants) =>
        MutationReport.Create("1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddSeconds(3), [new MutationBuildResult
        {
            ProjectName = "Calc",
            ProjectPath = Path.Combine(Path.GetTempPath(), "repo", "Calc", "Calc.csproj"),
            Language = "csharp",
            Mutants = mutants,
            Timings = new PhaseTimings(),
        }], thresholds);

    // 2 killed, 1 survived, 1 no coverage: score 50%.
    private static Mutant[] Mixed() =>
        [M(1, 2, MutantStatus.Killed), M(2, 3, MutantStatus.Killed), M(3, 4, MutantStatus.Survived, "Sub/Other.cs", "x + 1", "x - 1"), M(4, 5, MutantStatus.NoCoverage)];

    private static async Task<(int Exit, string Output, string Error)> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = await CliApp.RunAsync(args, "dotnet mutate", output, error, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString());
    }

    [Fact]
    public void Parses_the_new_options_and_the_report_command()
    {
        CommandLine run = CommandLine.Parse(["--format", "json", "--fail-on-survivors", "--reporter", "github"]);
        CommandLine report = CommandLine.Parse(["report", "mutant", "12", "--report=x.json", "--file", "**/A.cs"]);

        Assert.Empty(run.Errors);
        Assert.Equal("json", run.Value("--format"));
        Assert.True(run.Has("--fail-on-survivors"));
        Assert.Equal("report", report.Command);
        Assert.Equal(["mutant", "12"], report.Positionals);
        Assert.Equal("x.json", report.Value("--report"));
        Assert.Equal(OutputFormat.Json, RunRecord.ParseFormat("JSON"));
        Assert.Equal(OutputFormat.Text, RunRecord.ParseFormat(null));
        Assert.Null(RunRecord.ParseFormat("xml"));
    }

    [Fact]
    public void Exit_codes_are_stable()
    {
        Assert.Equal(0, CliApp.Success);
        Assert.Equal(1, CliApp.Failure);
        Assert.Equal(2, CliApp.UsageError);
        Assert.Equal(3, CliApp.ScoreBelowBreak);
        Assert.Equal(4, CliApp.Incomplete);
        Assert.Equal(5, CliApp.SurvivorsFound);
    }

    [Fact]
    public void Incomplete_wins_over_break_which_wins_over_survivors()
    {
        MutationReport report = Report(null, Mixed());
        var breaking = new MutationThresholds(80, 60, 70);
        var error = new StringWriter();

        Assert.Equal(CliApp.Success, new RunRecord(TextWriter.Null).ScoreExitCode(report, MutationThresholds.Default, error));
        Assert.Equal(CliApp.SurvivorsFound, new RunRecord(TextWriter.Null) { FailOnSurvivors = true }.ScoreExitCode(report, MutationThresholds.Default, error));
        Assert.Equal(CliApp.ScoreBelowBreak, new RunRecord(TextWriter.Null) { FailOnSurvivors = true }.ScoreExitCode(report, breaking, error));
        var incomplete = new RunRecord(TextWriter.Null) { FailOnSurvivors = true };
        incomplete.Completion.MarkIncomplete("time budget of 10 minutes reached");
        Assert.Equal(CliApp.Incomplete, incomplete.ScoreExitCode(report, breaking, error));
        Assert.Contains("time budget of 10 minutes reached", error.ToString(), StringComparison.Ordinal);
        Assert.Equal(CliApp.Success, new RunRecord(TextWriter.Null) { FailOnSurvivors = true }.ScoreExitCode(Report(null, M(1, 2, MutantStatus.Killed)), MutationThresholds.Default, error));
    }

    [Fact]
    public void Json_summary_has_score_thresholds_counts_and_survivors()
    {
        var thresholds = new MutationThresholds(80, 40, 30);
        var run = new RunRecord(TextWriter.Null) { Report = Report(thresholds, Mixed()), Thresholds = thresholds, ReportPaths = ["/x/mutate-report.json"], Target = "/x/Calc.csproj" };

        string json = run.ToJson(CliApp.Success);

        Assert.DoesNotContain('\n', json);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        Assert.Equal(0, root.GetProperty("exitCode").GetInt32());
        Assert.Equal("passed", root.GetProperty("result").GetString());
        Assert.True(root.GetProperty("complete").GetBoolean());
        Assert.Equal(50, root.GetProperty("score").GetDouble());
        Assert.Equal(66.67, root.GetProperty("coveredScore").GetDouble());
        Assert.Equal(30, root.GetProperty("thresholds").GetProperty("break").GetDouble());
        Assert.Equal("warning", root.GetProperty("thresholds").GetProperty("level").GetString());
        Assert.True(root.GetProperty("thresholds").GetProperty("passed").GetBoolean());
        Assert.Equal(4, root.GetProperty("counts").GetProperty("total").GetInt32());
        Assert.Equal(1, root.GetProperty("counts").GetProperty("noCoverage").GetInt32());
        Assert.Equal(MutationScore.StopsCount, root.GetProperty("scoringRule").GetInt32());
        Assert.Equal(0, root.GetProperty("counts").GetProperty("timeout").GetInt32());
        Assert.Equal(0, root.GetProperty("counts").GetProperty("hitLimit").GetInt32());
        Assert.False(root.GetProperty("notCounted").TryGetProperty("timeout", out _));
        Assert.Equal(0, root.GetProperty("notCounted").GetProperty("unconfirmed").GetInt32());
        Assert.Equal(0, root.GetProperty("notCounted").GetProperty("compileError").GetInt32());
        Assert.Equal("/x/mutate-report.json", root.GetProperty("reports")[0].GetString());
        JsonElement survivor = Assert.Single(root.GetProperty("survivors").EnumerateArray());
        Assert.Equal("Sub/Other.cs", survivor.GetProperty("file").GetString());
        Assert.Equal(4, survivor.GetProperty("line").GetInt32());
        Assert.Equal("x + 1", survivor.GetProperty("original").GetString());
        Assert.Equal("x - 1", survivor.GetProperty("replacement").GetString());
        Assert.Equal("rel.lt-to-le", survivor.GetProperty("mutator").GetString());
    }

    [Fact]
    public void Json_summary_of_a_run_without_a_report_still_parses()
    {
        var run = new RunRecord(TextWriter.Null);
        run.Completion.MarkIncomplete("cancelled");

        using JsonDocument document = JsonDocument.Parse(run.ToJson(CliApp.Incomplete));

        Assert.Equal("incomplete", document.RootElement.GetProperty("result").GetString());
        Assert.False(document.RootElement.GetProperty("complete").GetBoolean());
        Assert.Equal("cancelled", document.RootElement.GetProperty("incompleteReasons")[0].GetString());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("score").ValueKind);
    }

    [Fact]
    public void Json_summary_lists_at_most_twenty_survivors()
    {
        Mutant[] many = [.. Enumerable.Range(1, 30).Select(i => M(i, i, MutantStatus.Survived))];
        var run = new RunRecord(TextWriter.Null) { Report = Report(null, many) };

        using JsonDocument document = JsonDocument.Parse(run.ToJson(CliApp.Success));

        Assert.Equal(RunRecord.MaxSurvivors, document.RootElement.GetProperty("survivors").GetArrayLength());
        Assert.Equal(30, document.RootElement.GetProperty("counts").GetProperty("survived").GetInt32());
    }

    [Fact]
    public async Task An_unknown_format_is_a_usage_error()
    {
        (int exit, _, string error) = await RunAsync("--format", "xml");

        Assert.Equal(CliApp.UsageError, exit);
        Assert.Contains("Unknown format 'xml'", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Json_mode_prints_only_json_on_stdout_even_when_the_run_fails_early()
    {
        (int exit, string output, string error) = await RunAsync("--format", "json", "--project", Path.Combine(_root, "missing.csproj"));

        Assert.Equal(CliApp.UsageError, exit);
        Assert.Contains("Project not found", error, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(output);
        Assert.Equal(CliApp.UsageError, document.RootElement.GetProperty("exitCode").GetInt32());
        Assert.Equal("usage-error", document.RootElement.GetProperty("result").GetString());
    }

    [Fact]
    public async Task A_cancelled_run_exits_incomplete()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var output = new StringWriter();
        var error = new StringWriter();
        string project = Path.Combine(SolutionSample.RepositoryRoot(), "tests", "fixtures", "Calculator", "Calculator.csproj");

        int exit = await CliApp.RunAsync(["--format", "json", "--project", project, "--output", Path.Combine(_root, "out")], "dotnet mutate", output, error, cancelled.Token);

        Assert.Equal(CliApp.Incomplete, exit);
        using JsonDocument document = JsonDocument.Parse(output.ToString());
        Assert.Equal("incomplete", document.RootElement.GetProperty("result").GetString());
    }

    [Fact]
    public async Task Help_documents_every_exit_code_and_the_new_options()
    {
        (_, string help, _) = await RunAsync("--help");

        Assert.Contains("--format <text|json>", help, StringComparison.Ordinal);
        Assert.Contains("--ignore-method <name>", help, StringComparison.Ordinal);
        Assert.Contains("--fail-on-survivors", help, StringComparison.Ordinal);
        Assert.Contains("report survivors", help, StringComparison.Ordinal);
        Assert.Contains("github (a Markdown job summary", help, StringComparison.Ordinal);
        foreach (string code in new[] { "0  success", "1  the run failed", "2  bad arguments", "3  the mutation score", "4  the run is incomplete", "5  a mutant survived" })
        {
            Assert.Contains(code, help, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Github_summary_is_appended_to_the_step_summary_or_written_to_the_output_folder()
    {
        MutationReport report = Report(new MutationThresholds(80, 60, 0), Mixed());
        string stepSummary = Path.Combine(_root, "step-summary.md");
        await File.WriteAllTextAsync(stepSummary, "earlier step\n", TestContext.Current.CancellationToken);

        string appended = await GitHubReporter.WriteSummaryAsync(report, MutationThresholds.Default, _root, name => name == "GITHUB_STEP_SUMMARY" ? stepSummary : null, TestContext.Current.CancellationToken);
        string local = await GitHubReporter.WriteSummaryAsync(report, MutationThresholds.Default, _root, _ => null, TestContext.Current.CancellationToken);

        Assert.Equal(stepSummary, appended);
        string text = await File.ReadAllTextAsync(stepSummary, TestContext.Current.CancellationToken);
        Assert.StartsWith("earlier step\n", text, StringComparison.Ordinal);
        Assert.Contains("**Score 50.0%**", text, StringComparison.Ordinal);
        Assert.Contains("Thresholds: high 80%", text, StringComparison.Ordinal);
        Assert.Contains("| Survived | 1 |", text, StringComparison.Ordinal);
        Assert.Contains("`Sub/Other.cs:4`", text, StringComparison.Ordinal);
        Assert.Equal(Path.Combine(_root, GitHubReporter.FileName), local);
        Assert.True(File.Exists(local));
    }

    [Fact]
    public void Github_annotations_only_under_actions_relative_to_the_workspace_escaped_and_capped()
    {
        string workspace = Path.Combine(Path.GetTempPath(), "repo");
        Mutant tricky = M(1, 7, MutantStatus.Survived, "Calc.cs", "a, b", "a:\nb");
        var output = new StringWriter();

        Assert.Equal(0, GitHubReporter.WriteAnnotations(Report(null, tricky), output, _ => null, _root));
        Assert.Equal("", output.ToString());

        int written = GitHubReporter.WriteAnnotations(Report(null, tricky), output, name => name switch
        {
            "GITHUB_ACTIONS" => "true",
            "GITHUB_WORKSPACE" => workspace,
            _ => null,
        }, _root);

        Assert.Equal(1, written);
        string line = output.ToString().TrimEnd();
        Assert.StartsWith("::warning file=Calc/Calc.cs,line=7,col=5,endLine=7,title=Survived mutant%3A rel.lt-to-le::Mutant 1 survived: a, b -> a: b", line, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', line);

        var many = new StringWriter();
        Assert.Equal(GitHubReporter.MaxAnnotations, GitHubReporter.WriteAnnotations(Report(null, [.. Enumerable.Range(1, 60).Select(i => M(i, i, MutantStatus.Survived))]), many, name => name == "GITHUB_ACTIONS" ? "true" : null, _root));
        Assert.Contains("::notice title=mutate.net::10 more surviving mutants", many.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Report_commands_answer_from_an_existing_report()
    {
        string path = Path.Combine(_root, "mutate-report.json");
        await using (FileStream stream = File.Create(path))
        {
            await Report(null, Mixed()).WriteAsync(stream, TestContext.Current.CancellationToken);
        }

        (int exit, string text, _) = await RunAsync("report", "survivors", "--report", path);
        Assert.Equal(CliApp.Success, exit);
        Assert.Contains("1 surviving mutant(s)", text, StringComparison.Ordinal);
        Assert.Contains("#3     Sub/Other.cs:4:5  x + 1 -> x - 1  (rel.lt-to-le)", text, StringComparison.Ordinal);

        (_, string json, _) = await RunAsync("report", "survivors", "--report", path, "--format", "json");
        using (JsonDocument document = JsonDocument.Parse(json))
        {
            Assert.Equal(1, document.RootElement.GetProperty("count").GetInt32());
            Assert.Equal(3, document.RootElement.GetProperty("survivors")[0].GetProperty("id").GetInt32());
        }

        (_, string filtered, _) = await RunAsync("report", "survivors", "--report", path, "--file", "Calc.cs", "--format", "json");
        using (JsonDocument document = JsonDocument.Parse(filtered))
        {
            Assert.Equal(0, document.RootElement.GetProperty("count").GetInt32());
        }

        (_, string matched, _) = await RunAsync("report", "survivors", "--report", path, "--file", "Sub/**", "--format", "json");
        Assert.Contains("\"count\":1", matched, StringComparison.Ordinal);

        (exit, string mutant, _) = await RunAsync("report", "mutant", "1", "--report", path);
        Assert.Equal(CliApp.Success, exit);
        Assert.Contains("Status    Killed", mutant, StringComparison.Ordinal);
        Assert.Contains("Location  Calc.cs:2:5-2:10", mutant, StringComparison.Ordinal);
        Assert.Contains("Change    a < b -> a <= b", mutant, StringComparison.Ordinal);
        Assert.Contains("2 covering; killed by CalcTests.Compares", mutant, StringComparison.Ordinal);

        (_, string byKey, _) = await RunAsync("report", "mutant", new MutantKey(3).ToString(), "--report", path, "--format", "json");
        using (JsonDocument document = JsonDocument.Parse(byKey))
        {
            Assert.Equal("Survived", document.RootElement.GetProperty("status").GetString());
            Assert.Equal("x + 1", document.RootElement.GetProperty("original").GetString());
            Assert.Equal(2, document.RootElement.GetProperty("coveringTests").GetInt32());
        }

        Assert.Equal(CliApp.Failure, (await RunAsync("report", "mutant", "99", "--report", path)).Exit);
        Assert.Equal(CliApp.Failure, (await RunAsync("report", "survivors", "--report", Path.Combine(_root, "none.json"))).Exit);
        Assert.Equal(CliApp.UsageError, (await RunAsync("report", "--report", path)).Exit);
        Assert.Equal(CliApp.UsageError, (await RunAsync("report", "mutant", "--report", path)).Exit);
    }

    [Fact]
    public async Task Format_and_fail_on_survivors_are_read_from_mutate_json()
    {
        string path = Path.Combine(_root, "mutate.json");
        await File.WriteAllTextAsync(path, """{ "format": "json", "failOnSurvivors": true }""", TestContext.Current.CancellationToken);

        MutateConfig config = await MutateConfig.ReadAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal("json", config.Format);
        Assert.True(config.FailOnSurvivors);
    }

    [Fact]
    public void Run_completion_collects_distinct_reasons()
    {
        var completion = new RunCompletion();
        Assert.True(completion.IsComplete);

        completion.MarkIncomplete("budget");
        completion.MarkIncomplete("budget");
        completion.MarkIncomplete("cancelled");

        Assert.False(completion.IsComplete);
        Assert.Equal(["budget", "cancelled"], completion.Reasons);
    }
}

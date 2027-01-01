using System.ComponentModel;
using System.Text.Json;
using MutateNet.Core;
using MutateNet.Mtp;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>The lines a run prints while it goes and at its end.</summary>
public sealed class ConsoleTextTests : IDisposable
{
    private readonly StringWriter _output = new();
    private readonly FakeTime _time = new();

    private string Output => _output.ToString().ReplaceLineEndings("\n");

    public void Dispose() => _output.Dispose();

    [Theory]
    [InlineData(1200, 4000, 130, "1200/4000 mutants tested (30%), 2m10s elapsed, about 5m03s left")]
    [InlineData(1, 2, 59.4, "1/2 mutants tested (50%), 59s elapsed, about 59s left")]
    [InlineData(1, 2, 60, "1/2 mutants tested (50%), 1m00s elapsed, about 1m00s left")]
    [InlineData(1, 2, 3599, "1/2 mutants tested (50%), 59m59s elapsed, about 59m59s left")]
    [InlineData(1, 2, 3600, "1/2 mutants tested (50%), 1h00m elapsed, about 1h00m left")]
    [InlineData(1, 3, 93900, "1/3 mutants tested (33%), 26h05m elapsed, about 52h10m left")]
    [InlineData(0, 3, 5, "0/3 mutants tested (0%), 5s elapsed")]
    [InlineData(3, 3, 5, "3/3 mutants tested (100%), 5s elapsed")]
    [InlineData(0, 0, 5, "0/0 mutants tested (0%), 5s elapsed")]
    public void Progress_estimates_the_time_left(int done, int total, double seconds, string line) =>
        Assert.Equal(line, CliApp.MutantProgressLine(done, total, TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Added_hosts_are_explained_when_there_are_more_than_asked_for()
    {
        Assert.Equal(
            "  the hosts kept 23% of the cores busy in the coverage pass: running 4 at once instead of 2 (--concurrency fixes the number)",
            CliApp.AutoConcurrencyLine(new SchedulerProgress(0, 9, null) { Concurrency = 4, HostCpuUtilization = 0.23 }, 2));
        Assert.Null(CliApp.AutoConcurrencyLine(new SchedulerProgress(0, 9, null) { Concurrency = 4, HostCpuUtilization = 0.23 }, 4));
        Assert.Null(CliApp.AutoConcurrencyLine(new SchedulerProgress(0, 9, null) { Concurrency = 4 }, 2));
    }

    [Fact]
    public void The_coverage_pass_shows_every_tenth_or_every_15_seconds()
    {
        CliApp.CoverageProgressPrinter(new StepReporter(_output, verbose: false), "--test-filter", _time)(new CoverageProgress("A.Tests", 0, 5, 9));
        Action<CoverageProgress> print = CliApp.CoverageProgressPrinter(new StepReporter(_output, verbose: false), null, _time);
        void At(int done, int seconds)
        {
            _time.Advance(TimeSpan.FromSeconds(seconds));
            print(new CoverageProgress("B.Tests", done, 200, 200));
        }

        At(0, 0);
        At(1, 1); // 0%
        At(19, 1); // 9%
        At(20, 1); // 10%
        At(21, 14); // 10%, 14 seconds later
        At(22, 1); // 15 seconds later
        At(41, 1); // 20%, but not 10 more than 11%
        At(42, 1); // 21%
        At(199, 0);
        At(200, 0); // the end, though 1% later

        Assert.Equal("""
              A.Tests: --test-filter selected 5 of 9 tests; coverage pass
              B.Tests: 200 tests; coverage pass
              B.Tests: coverage 20/200 tests (10%), 3s elapsed
              B.Tests: coverage 22/200 tests (11%), 18s elapsed
              B.Tests: coverage 42/200 tests (21%), 20s elapsed
              B.Tests: coverage 199/200 tests (99%), 20s elapsed
              B.Tests: coverage 200/200 tests (100%), 20s elapsed

            """.ReplaceLineEndings("\n"), Output);
    }

    [Fact]
    public void Property_inputs_are_a_detail_when_fixed_and_a_note_when_not()
    {
        CliApp.PropertyInputsPrinter(new StepReporter(_output, verbose: false), "/x/A.Tests.dll", 7)(new PropertyTestInputsResult(["CsCheck"], []));
        Assert.Equal("", Output);

        CliApp.PropertyInputsPrinter(new StepReporter(_output, verbose: true), "/x/A.Tests.dll", 7)(new PropertyTestInputsResult(["CsCheck", "FsCheck"], ["Other"]));
        Assert.Matches(@"^\[ *\d+\.\ds\]   A\.Tests: CsCheck and FsCheck inputs come from seed 7, the same in every run\n\[ *\d+\.\ds\] note: this version of Other in A\.Tests is not known, so its tests use random inputs and verdicts may differ between runs\.\n$", Output);
        _output.GetStringBuilder().Clear();
        CliApp.PropertyInputsPrinter(new StepReporter(_output, verbose: true), "/x/A.Tests.dll", 7)(new PropertyTestInputsResult([], []));
        Assert.Equal("", Output);
    }

    [Theory]
    [InlineData(0, 0, 0, 0, 0, null)]
    [InlineData(3, 0, 0, 0, 0, "3 kills confirmed on the original code in 1.3 s; no killing test failed without its mutant.")]
    [InlineData(3, 2, 1, 5, 0, "3 kills confirmed on the original code in 1.3 s; 5 flaky test(s) also fail without a mutant (T1, T2, T3, T4, T5): 2 mutant(s) tested again without them, 1 now survive.")]
    [InlineData(3, 0, 0, 0, 2, "3 kills confirmed on the original code in 1.3 s; 2 could not be checked, their tests timed out or crashed without a mutant; no killing test failed without its mutant.")]
    [InlineData(0, 0, 0, 0, 1, "0 kills confirmed on the original code in 1.3 s; 1 could not be checked, their tests timed out or crashed without a mutant; no killing test failed without its mutant.")]
    [InlineData(3, 2, 1, 1, 4, "3 kills confirmed on the original code in 1.3 s; 4 could not be checked, their tests timed out or crashed without a mutant; 1 flaky test(s) also fail without a mutant (T1): 2 mutant(s) tested again without them, 1 now survive.")]
    [InlineData(0, 0, 0, 6, 0, "0 kills confirmed on the original code in 1.3 s; 6 flaky test(s) also fail without a mutant (T1, T2, T3, T4, T5, ...): 0 mutant(s) tested again without them, 0 now survive.")]
    public void Confirmed_kills_are_summed_up(int confirmed, int retested, int unconfirmed, int flaky, int uncheckedKills, string? line) =>
        Assert.Equal(line, CliApp.ConfirmLine(new SchedulerResult(1, default, default, 1)
        {
            ConfirmedKills = confirmed,
            RetestedKills = retested,
            UnconfirmedKills = unconfirmed,
            UncheckedKills = uncheckedKills,
            ConfirmTime = TimeSpan.FromMilliseconds(1250.1),
            FlakyTests = [.. Enumerable.Range(1, flaky).Select(i => "T" + i)],
        }));

    [Fact]
    public void An_incomplete_run_says_why()
    {
        Assert.Null(CliApp.IncompleteLine(null));
        Assert.Null(CliApp.IncompleteLine(new SchedulerResult(1, default, default, 1)));
        Assert.Equal("INCOMPLETE Out of time. The score covers only the mutants that were tested.", CliApp.IncompleteLine(new SchedulerResult(1, default, default, 1) { Untested = 1, IncompleteReason = "Out of time." }));
    }

    [Fact]
    public void Equivalent_mutants_are_counted_by_filter()
    {
        static EquivalentMutant E(string filter) => new("A.cs", 7, "arith.x", "equivalent." + filter, "x * 1", "x / 1");

        Assert.Equal("1 equivalent mutant filtered (b 1); --keep-equivalent keeps them", CliApp.EquivalentLine([E("b")]));
        Assert.Equal("5 equivalent mutants filtered (c 3, a 1, b 1); --keep-equivalent keeps them", CliApp.EquivalentLine([E("b"), E("c"), E("a"), E("c"), E("c")]));
        Assert.Equal(["equivalent: P/A.cs:7  x * 1 -> x / 1  (arith.x, equivalent.b)"], CliApp.EquivalentDetails([E("b")], "P/"));
    }

    [Fact]
    public void Timings_line_up()
    {
        Assert.Equal("  load             1235 ms", CliApp.TimingLine("load", TimeSpan.FromMilliseconds(1234.6), null));
        Assert.Equal("  load             1235 ms   cpu       12 ms   alloc      1.5 MB", CliApp.TimingLine("load", TimeSpan.FromMilliseconds(1234.6), new ResourceUse(AllocatedBytes: 1572864, CpuTime: TimeSpan.FromMilliseconds(12))));
    }

    [Theory]
    [InlineData(null, "n/a")]
    [InlineData(66.666, "66.7%")]
    [InlineData(100.0, "100.0%")]
    public void Scores_have_one_decimal(double? score, string text) => Assert.Equal(text, CliApp.Percent(score));

    [Fact]
    public void Sources_come_from_the_build_before_the_disk()
    {
        using var box = new CliSandbox();
        string project = box.Write("src/Shop.csproj");
        box.Write("src/A.cs", "disk");
        var report = new ReportProject("Shop", project, "csharp", null, [], []);
        var result = new MutationBuildResult
        {
            ProjectName = "Shop",
            ProjectPath = project,
            Language = "csharp",
            Mutants = [],
            Timings = Timings(),
            SourceTexts = new Dictionary<string, string> { ["G.cs"] = "generated", ["A.cs"] = "built" },
        };

        Func<ReportProject, string, string?> read = CliApp.ReadSourceOf(result);

        Assert.Equal(("generated", "built", "disk", null), (read(report, "G.cs"), read(report, "A.cs"), CliApp.ReadSource(report, "A.cs"), read(report, "B.cs")));
    }

    [Fact]
    public async Task A_long_step_shows_that_it_still_runs()
    {
        var steps = new StepReporter(_output, verbose: false, _time);
        var work = new TaskCompletionSource<int>();

        Task<int> step = steps.StepAsync("mutate.net 1: Building A", () => work.Task, TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromSeconds(9));
        Assert.Equal("mutate.net 1: Building A\n", Output);
        _time.Advance(TimeSpan.FromSeconds(1));
        await OutputAsync("mutate.net 1: Building A\n  still building A (10 s)\n");
        _time.Advance(TimeSpan.FromSeconds(10));
        await OutputAsync("mutate.net 1: Building A\n  still building A (10 s)\n  still building A (20 s)\n");
        work.SetResult(5);

        Assert.Equal(5, await step);
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("mutate.net 1: Building A\n  still building A (10 s)\n  still building A (20 s)\n  finished building A in 20.0 s\n", Output);
    }

    // The heartbeat goes on on the thread pool once its timer has fired.
    private async Task OutputAsync(string expected)
    {
        for (int i = 0; Output != expected && i < 1000; i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.Equal(expected, Output);
    }

    [Theory]
    [InlineData(1999, "")]
    [InlineData(2000, "  finished building in 2.0 s\n")]
    public async Task Steps_of_two_seconds_say_how_long_they_took(int milliseconds, string finished)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => new StepReporter(_output, verbose: false, _time).StepAsync<int>("Building", () =>
        {
            _time.Advance(TimeSpan.FromMilliseconds(milliseconds));
            throw new InvalidOperationException();
        }, TestContext.Current.CancellationToken));

        Assert.Equal("Building\n" + finished, Output);
    }

    [Fact]
    public async Task A_step_without_a_label_is_no_problem()
    {
        await new StepReporter(_output, verbose: true).StepAsync("", () => Task.FromResult(1), TestContext.Current.CancellationToken);

        Assert.Matches(@"^\[ *\d+\.\ds\] \n\[ *\d+\.\ds\]   finished  in 0\.0 s\n$", Output);
    }

    [Fact]
    public void The_start_of_the_process_may_be_unknown()
    {
        Assert.InRange(StepReporter.Since(() => DateTime.Now.AddMinutes(-5)), TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(6));
        Assert.True(StepReporter.SinceProcessStart() > TimeSpan.Zero);
        foreach (Exception unknown in (Exception[])[new InvalidOperationException(), new NotSupportedException(), new Win32Exception()])
        {
            Assert.Equal(TimeSpan.Zero, StepReporter.Since(() => throw unknown));
        }
    }

    [Fact]
    public void The_json_summary_has_every_key_in_order()
    {
        var run = new RunRecord(_output, _time)
        {
            Report = Report(("Shop", [Mutant(1, MutantStatus.Killed), Mutant(2, MutantStatus.Survived), Mutant(3, MutantStatus.NoCoverage), Mutant(4, MutantStatus.Timeout), Mutant(5, MutantStatus.HitLimit), Mutant(6, MutantStatus.HitLimit), Mutant(7, MutantStatus.CompileError), Mutant(8, MutantStatus.RuntimeError), Mutant(9, MutantStatus.Ignored), Mutant(10), Mutant(11, MutantStatus.Unconfirmed)])),
            Thresholds = new MutationThresholds(80, 60, 70),
            Target = "Shop.csproj",
            Testing = new SchedulerResult(11, default, default, 12, 13),
            ReportPaths = ["a.json", "b.html"],
        };
        _time.Advance(TimeSpan.FromMilliseconds(1234.5678));

        string json = run.ToJson(CliApp.ScoreBelowBreak);

        MutationScore score = run.Report.Score;
        Assert.Equal(
            $$"""{"tool":"mutate.net","version":"{{CliApp.Version}}","exitCode":3,"result":"score-below-break","complete":true,"incompleteReasons":[],"kind":"project","target":"Shop.csproj","score":"""
            + $$"""{{JsonSerializer.Serialize(Math.Round(score.Score!.Value, 2))}}"""
            + $$""","scoringRule":2,"coveredScore":{{JsonSerializer.Serialize(Math.Round(score.CoveredScore!.Value, 2))}}"""
            + $$""","thresholds":{"high":80,"low":60,"break":70,"level":"{{run.Thresholds.Classify(score.Score)}}","passed":false}"""
            + $$""","counts":{"total":{{score.Total}},"killed":1,"timeout":1,"hitLimit":2,"survived":1,"noCoverage":1,"pending":1},"notCounted":{"unconfirmed":1,"compileError":1,"runtimeError":1,"ignored":1}"""
            + ""","tests":11,"tested":12,"reused":13,"durationMs":1235,"reports":["a.json","b.html"]"""
            + ""","survivors":[{"id":2,"project":"Shop","file":"Shop.cs","line":3,"column":5,"mutator":"rel.lt-to-le","original":"a < b","replacement":"a <= b"}]}""",
            json);
    }

    [Fact]
    public void The_json_summary_of_a_run_that_did_not_start_says_so()
    {
        var run = new RunRecord(_output, _time) { Kind = "solution", Thresholds = new MutationThresholds(80, 60, 40) };
        run.Completion.MarkIncomplete("one");
        run.Completion.MarkIncomplete("two");

        Assert.Equal(
            $$"""{"tool":"mutate.net","version":"{{CliApp.Version}}","exitCode":1,"result":"failed","complete":false,"incompleteReasons":["one","two"],"kind":"solution","score":null,"scoringRule":null,"coveredScore":null"""
            + ""","thresholds":{"high":80,"low":60,"break":40,"passed":true},"counts":null,"notCounted":null,"durationMs":0,"reports":[],"survivors":[]}""",
            run.ToJson(CliApp.Failure));
        Assert.Contains("\"complete\":false,\"incompleteReasons\":[],\"kind\":\"project\",\"score\":null,\"scoringRule\":null,\"coveredScore\":null,\"thresholds\":null,", new RunRecord(_output, _time).ToJson(CliApp.Incomplete), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "passed")]
    [InlineData(1, "failed")]
    [InlineData(2, "usage-error")]
    [InlineData(3, "score-below-break")]
    [InlineData(4, "incomplete")]
    [InlineData(5, "survivors")]
    [InlineData(6, "unknown")]
    public void Exit_codes_have_names(int code, string name) => Assert.Equal(name, RunRecord.ResultName(code));

    [Theory]
    [InlineData(null, "Text")]
    [InlineData("", "Text")]
    [InlineData(" Text ", "Text")]
    [InlineData("JSON", "Json")]
    [InlineData("xml", null)]
    public void Formats_are_text_or_json(string? value, string? format) => Assert.Equal(format, RunRecord.ParseFormat(value)?.ToString());

    [Fact]
    public void The_human_output_can_be_switched()
    {
        var error = new StringWriter();
        var run = new RunRecord(_output);
        Write(run.Human);
        run.UseFormat(OutputFormat.Json, error);
        Assert.Equal(OutputFormat.Json, run.Format);
        run.Human.Write("json");
        run.UseFormat(OutputFormat.Text, error);
        run.Human.Write("text");

        Assert.Equal("ab\nc\ntext", Output);
        Assert.Equal("json", error.ToString());
        Assert.Same(_output.Encoding, run.Human.Encoding);

        static void Write(TextWriter writer)
        {
            writer.Write('a');
            writer.Write("b");
            writer.WriteLine();
            writer.WriteLine("c");
        }
    }

    [Fact]
    public void Flushing_the_human_output_flushes_the_writer_under_it()
    {
        var stream = new MemoryStream();
        var inner = new StreamWriter(stream);
        var writer = new ForwardingWriter(inner);
        writer.Write("a");
        Assert.Equal(0, stream.Length);

        writer.Flush();

        Assert.Equal(1, stream.Length);
    }

    [Fact]
    public void Survivors_are_in_order_of_project_file_line_and_id()
    {
        MutationReport report = Report(
            ("B", [Mutant(1, MutantStatus.Survived)]),
            ("A", [Mutant(4, MutantStatus.Survived), Mutant(3, MutantStatus.Survived), Mutant(2, MutantStatus.Survived, line: 9), Mutant(5, MutantStatus.Survived, file: "A.cs", line: 99), Mutant(6, MutantStatus.Killed)]));

        Assert.Equal([5, 3, 4, 2, 1], RunRecord.Survivors(report).Select(r => r.Mutant.Id));
        Assert.Empty(RunRecord.Survivors(null));
    }

    [Fact]
    public void Paths_under_the_current_folder_are_shown_from_there()
    {
        using var box = new CliSandbox();

        Assert.Equal(Path.Combine("a", "b.json"), box.Host.RelativeToCurrent(box.PathOf("a", "b.json")));
        string outside = Path.GetFullPath(Path.Combine(box.Root, "..", "b.json"));
        Assert.Equal(outside, box.Host.RelativeToCurrent(outside));
    }

    [Fact]
    public void The_time_left_counts_from_the_end_of_the_coverage_pass()
    {
        Action<SchedulerProgress> print = CliApp.MutantProgressPrinter(new StepReporter(_output, verbose: false), 2, _time);
        _time.Advance(TimeSpan.FromSeconds(100));
        print(new SchedulerProgress(0, 4, null) { Concurrency = 3, HostCpuUtilization = 0.5 });
        _time.Advance(TimeSpan.FromSeconds(10));
        print(new SchedulerProgress(1, 4, Mutant(1)) { Concurrency = 3 });
        _time.Advance(TimeSpan.FromSeconds(20));
        // More processes in the middle of the run do not start the clock again.
        print(new SchedulerProgress(1, 4, null) { Concurrency = 4, BusyCores = 0.25 });
        print(new SchedulerProgress(2, 4, Mutant(2)) { Concurrency = 4 });
        print(new SchedulerProgress(4, 4, Mutant(4)));
        // Verdicts in doubt are judged again after the last mutant.
        print(new SchedulerProgress(4, 4, null) { InDoubt = 30 });
        print(new SchedulerProgress(4, 4, Mutant(1)) { InDoubt = 30 });
        _time.Advance(TimeSpan.FromSeconds(15));
        print(new SchedulerProgress(4, 4, Mutant(2)) { InDoubt = 30 });
        print(new SchedulerProgress(0, 4, null) { Concurrency = 2 });

        Assert.Equal("""
              the hosts kept 50% of the cores busy in the coverage pass: running 3 at once instead of 2 (--concurrency fixes the number)
              1/4 mutants tested (25%), 10s elapsed, about 30s left
              25% of the cores were busy: running 4 at once from here on (--concurrency fixes the number)
              2/4 mutants tested (50%), 30s elapsed, about 30s left
              4/4 mutants tested (100%), 30s elapsed
              in doubt: testing 30 mutants again, because the test process they ran in broke, was stopped later or kept what other tests had set
              in doubt: 2/30 mutants tested (6%), 15s elapsed, about 3m30s left

            """.ReplaceLineEndings("\n"), Output);
    }

    [Fact]
    public void The_second_look_shows_how_far_it_is()
    {
        Action<SchedulerProgress> print = CliApp.MutantProgressPrinter(new StepReporter(_output, verbose: false), 2, _time);
        print(new SchedulerProgress(9, 9, null) { SecondLook = 40 });
        _time.Advance(TimeSpan.FromSeconds(5));
        print(new SchedulerProgress(9, 9, null) { SecondLook = 40, LookedAgain = 1 });
        _time.Advance(TimeSpan.FromSeconds(5));
        print(new SchedulerProgress(9, 9, null) { SecondLook = 40, LookedAgain = 10 });
        print(new SchedulerProgress(9, 9, null) { SecondLook = 40, LookedAgain = 40 });
        // Then every verdict, without a line.
        print(new SchedulerProgress(9, 9, Mutant(1)) { SecondLook = 40 });
        // The mutants that are judged again later start over.
        print(new SchedulerProgress(9, 9, null) { SecondLook = 1 });
        print(new SchedulerProgress(9, 9, null) { SecondLook = 1, LookedAgain = 1 });

        Output.ShouldBe("""
              second look: testing 40 mutants that a limit stopped again, with higher limits
              second look: 10/40 mutants tested (25%), 10s elapsed, about 30s left
              second look: 40/40 mutants tested (100%), 10s elapsed
              second look: testing 1 mutant that a limit stopped again, with higher limits
              second look: 1/1 mutants tested (100%), 0s elapsed

            """.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData(1, "  threads: testing 1 survivor again, with pauses where threads can meet\n")]
    [InlineData(21, "  threads: testing 21 survivors again, with pauses where threads can meet\n")]
    public void The_look_with_pauses_is_one_line_however_many_it_finds(int survivors, string line)
    {
        Action<SchedulerProgress> print = CliApp.MutantProgressPrinter(new StepReporter(_output, verbose: false), 2, _time);

        print(new SchedulerProgress(30, 30, null) { Pausing = survivors });
        print(new SchedulerProgress(30, 30, Mutant(1)) { Pausing = survivors });
        print(new SchedulerProgress(30, 30, Mutant(2)) { Pausing = survivors });

        Output.ShouldBe(line);
    }

    [Theory]
    [InlineData("a: Building b: c", "building b: c")]
    [InlineData(": Building", "building")]
    public async Task A_finished_step_drops_the_tools_name(string label, string shown)
    {
        await new StepReporter(_output, verbose: true, _time).StepAsync(label, () => Task.FromResult(1), TestContext.Current.CancellationToken);

        Assert.Contains($"  finished {shown} in 0.0 s\n", Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_reason_of_an_incomplete_run_is_named()
    {
        var run = new RunRecord(_output, _time);
        run.Completion.MarkIncomplete("one");
        run.Completion.MarkIncomplete("two");

        Assert.Equal(CliApp.Incomplete, run.ScoreExitCode(Report(("Shop", [])), MutationThresholds.Default, _output));
        Assert.Equal("The run is incomplete (one; two). Exiting with code 4.\n", Output);
    }
}

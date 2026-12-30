using System.Text.Json;

namespace MutateNet.Core.Tests;

public sealed class VerdictAuditTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Mutant M(int id, MutantStatus status = MutantStatus.Pending, bool reused = false) => new()
    {
        Id = id,
        Key = MutantKeyBuilder.Create().Append(id.ToString(System.Globalization.CultureInfo.InvariantCulture)).Build(),
        MutatorId = "arith.plus-to-minus",
        Description = "+ to -",
        FilePath = "Account.cs",
        Location = new SourceLocation(id, 1, id, 2, 0, 1),
        OriginalText = "a + b",
        ReplacementText = "a - b",
        Status = status,
        Reused = reused,
    };

    private static TestCoverage T(string id, params int[] mutants) => new(id, "Name." + id, Passed: true, TimeSpan.FromMilliseconds(5), mutants, "f");

    /// <summary>Tests whose real effect on a mutant can differ from what the coverage pass and a warm process say.</summary>
    private static ITestRunner Runner(CoverageResult coverage, Func<int, IReadOnlyList<string>, bool, string?> killer)
    {
        ITestRunner runner = Substitute.For<ITestRunner>();
        runner.RunCoveragePassAsync(Arg.Any<CancellationToken>()).Returns(coverage);
        runner.FindDoubtfulVerdictsAsync(Arg.Any<CancellationToken>()).Returns([]);
        runner.UncheckedVerdicts.Returns([]);
        runner.LookAgainAsync(Arg.Any<int>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<TimeSpan>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Answer);
        runner.RunMutantAsync(Arg.Any<int>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<TimeSpan>(), Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Answer);
        return runner;

        MutantRunResult Answer(NSubstitute.Core.CallInfo call) =>
             killer(call.ArgAt<int>(0), call.Arg<IReadOnlyList<string>>(), call.Arg<bool>()) is { } test
                ? new MutantRunResult(MutantStatus.Killed, test, TimeSpan.FromMilliseconds(1))
                : new MutantRunResult(MutantStatus.Survived, null, TimeSpan.FromMilliseconds(1));
    }

    private static Task<SchedulerResult> Run(Mutant[] mutants, ITestRunner runner, double percent = 100, ResultCache? cache = null) =>
        MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions { Concurrency = 1, AuditPercent = percent, Cache = cache }, null, Token);

    [Fact]
    public async Task Without_the_option_nothing_is_tested_again()
    {
        SchedulerResult result = await Run([M(1)], Runner(new CoverageResult([T("a", 1)], []), (_, _, _) => null), percent: 0);

        Assert.Null(result.Audit);
    }

    [Fact]
    public async Task Right_verdicts_agree_and_are_tested_with_every_test_in_a_fresh_process()
    {
        Mutant[] mutants = [M(1), M(2), M(3)];
        ITestRunner runner = Runner(new CoverageResult([T("a", 1), T("b", 2)], []), (id, tests, _) => id == 1 && tests.Contains("a") ? "a" : null);

        AuditReport audit = (await Run(mutants, runner)).Audit!;

        Assert.Multiple(
            () => audit.Mutants.Select(m => (m.Id, m.Status, m.AuditStatus, m.Outcome)).ShouldBe([
                (1, MutantStatus.Killed, MutantStatus.Killed, AuditOutcome.Agrees),
                (2, MutantStatus.Survived, MutantStatus.Survived, AuditOutcome.Agrees),
                (3, MutantStatus.NoCoverage, MutantStatus.Survived, AuditOutcome.Agrees)]),
            () => audit.Findings.ShouldBeEmpty(),
            () => audit.Problem.ShouldBeNull(),
            () => audit.Summary.ShouldBe("3 mutants tested again with every test in a fresh process, 0 of them with a verdict from an earlier run: no difference."),
            () => runner.Received(1).RunMutantAsync(3, Arg.Is<IReadOnlyList<string>>(t => t.SequenceEqual(new[] { "a", "b" })), Arg.Any<TimeSpan>(), true, Arg.Any<int>(), Arg.Any<CancellationToken>()));
    }

    [Fact]
    public async Task Planted_faults_are_found_and_change_no_verdict()
    {
        // 1: a test kills it that the coverage pass did not see reach it. 2: no test reaches it, says the coverage pass, but one does.
        // 3: a warm process kills it by what an earlier mutant left behind. 4: is right.
        Mutant[] mutants = [M(1), M(2), M(3), M(4)];
        ITestRunner runner = Runner(new CoverageResult([T("a", 1, 3, 4), T("b")], []), (id, tests, fresh) => id switch
        {
            1 or 2 => tests.Contains("b") ? "b" : null,
            3 => fresh ? null : "a",
            4 => "a",
            _ => null,
        });
        ResultCache cache = ResultCache.Empty();

        AuditReport audit = (await Run(mutants, runner, cache: cache)).Audit!;

        Assert.Multiple(
            () => audit.Findings.Select(m => (m.Id, m.Status, m.AuditStatus, m.Outcome, m.KillingTest)).ShouldBe([
                (1, MutantStatus.Survived, MutantStatus.Killed, AuditOutcome.Differs, "Name.b"),
                (2, MutantStatus.NoCoverage, MutantStatus.Killed, AuditOutcome.Differs, "Name.b"),
                (3, MutantStatus.Killed, MutantStatus.Survived, AuditOutcome.Differs, null)]),
            () => mutants.Select(m => m.Status).ShouldBe([MutantStatus.Survived, MutantStatus.NoCoverage, MutantStatus.Killed, MutantStatus.Killed]),
            () => audit.Summary.ShouldEndWith("3 ended differently."),
            // Only the right one is kept for the next run.
            () => cache.Count.ShouldBe(1),
            () => ReportFormats.AuditLine(audit.Mutants[0]).ShouldBe("Account.cs:1  arith.plus-to-minus (mutant 1): Survived, but Killed with every test in a fresh process (Name.b)"));
    }

    [Fact]
    public async Task A_stale_verdict_from_an_earlier_run_is_found_and_dropped()
    {
        var coverage = new CoverageResult([T("a", 1)], []);
        ResultCache cache = ResultCache.Empty();
        await Run([M(1)], Runner(coverage, (_, _, _) => "a"), percent: 0, cache);
        Mutant mutant = M(1);

        // The test no longer kills, and nothing told the cache.
        AuditReport audit = (await Run([mutant], Runner(coverage, (_, _, _) => null), cache: cache)).Audit!;

        Assert.Multiple(
            () => mutant.Reused.ShouldBeTrue(),
            () => audit.Findings.ShouldHaveSingleItem().Reused.ShouldBeTrue(),
            () => ReportFormats.AuditLine(audit.Mutants[0]).ShouldContain("Killed from an earlier run, but Survived"),
            () => cache.Count.ShouldBe(0));
    }

    [Fact]
    public async Task A_mutant_that_ends_differently_each_time_is_unsteady()
    {
        int runs = 0;
        AuditReport audit = (await Run([M(1)], Runner(new CoverageResult([T("a", 1)], []), (id, _, _) => id == 1 && ++runs == 2 ? "a" : null))).Audit!;

        Assert.Multiple(
            () => audit.Mutants.ShouldHaveSingleItem().Outcome.ShouldBe(AuditOutcome.Unsteady),
            () => audit.Mutants[0].AuditStatus.ShouldBe(MutantStatus.Killed),
            () => audit.Summary.ShouldEndWith("0 ended differently, 1 not the same way each time."),
            () => ReportFormats.AuditLine(audit.Mutants[0]).ShouldEndWith("in one of two runs"));
    }

    [Fact]
    public async Task Tests_that_fail_without_a_mutant_are_left_out()
    {
        ITestRunner runner = Runner(new CoverageResult([T("a", 1), T("flaky")], []), (_, tests, _) => tests.Contains("flaky") ? "flaky" : null);

        AuditReport audit = (await Run([M(1)], runner)).Audit!;

        Assert.Multiple(
            () => audit.LeftOut.ShouldBe(["Name.flaky"]),
            () => audit.Findings.ShouldBeEmpty(),
            () => audit.Summary.ShouldEndWith("Left out, because they fail without a mutant too: Name.flaky."));
    }

    [Fact]
    public async Task When_no_test_passes_without_a_mutant_it_says_so()
    {
        AuditReport audit = (await Run([M(1)], Runner(new CoverageResult([T("a", 1)], []), (id, _, _) => id == 0 ? "a" : null))).Audit!;

        Assert.Multiple(
            () => audit.Mutants.ShouldBeEmpty(),
            () => audit.Problem.ShouldNotBeNull(),
            () => audit.Summary.ShouldContain("nothing could be checked"));
    }

    [Fact]
    public async Task A_stop_keeps_the_verdicts_and_says_that_the_audit_ended()
    {
        using var stop = new CancellationTokenSource();
        Mutant mutant = M(1);
        ITestRunner runner = Runner(new CoverageResult([T("a", 1)], []), (id, _, _) =>
        {
            if (id == 0)
            {
                stop.Cancel();
            }

            return id == 1 ? "a" : null;
        });

        SchedulerResult result = await MutantScheduler.RunAsync([mutant], runner, new SchedulerOptions { Concurrency = 1, AuditPercent = 100 }, null, stop.Token);

        Assert.Multiple(
            () => mutant.Status.ShouldBe(MutantStatus.Killed),
            () => result.Audit!.Problem.ShouldBe("The audit was stopped before its end."),
            () => result.Audit!.Mutants.ShouldBeEmpty());
    }

    [Fact]
    public async Task Too_little_memory_ends_only_the_audit()
    {
        ITestRunner runner = Runner(new CoverageResult([T("a", 1)], []), (id, _, _) => id == 0 ? throw new NotEnoughMemoryException("Full.") : "a");

        SchedulerResult? result = null;
        await Should.NotThrowAsync(async () => result = await Run([M(1)], runner));

        result!.Audit!.Problem.ShouldBe("The audit ended early: Full.");
    }

    [Theory]
    [InlineData(10, 2, 1)]
    [InlineData(50, 10, 1)]
    [InlineData(100, 20, 2)]
    public void The_sample_takes_its_share_of_every_outcome_and_of_reused_verdicts(double percent, int killed, int others)
    {
        Mutant[] mutants =
        [
            .. Enumerable.Range(1, 20).Select(i => M(i, MutantStatus.Killed)),
            .. new[] { MutantStatus.Survived, MutantStatus.NoCoverage, MutantStatus.Timeout, MutantStatus.HitLimit, MutantStatus.RuntimeError, MutantStatus.CompileError, MutantStatus.Ignored, MutantStatus.Pending }
                .SelectMany((s, i) => new[] { M(100 + (2 * i), s), M(101 + (2 * i), s) }),
            M(200, MutantStatus.Killed, reused: true), M(201, MutantStatus.Killed, reused: true),
        ];

        IReadOnlyList<Mutant> picked = VerdictAudit.Pick(mutants, percent, new Random(1));

        Assert.Multiple(
            () => picked.Count(m => m is { Status: MutantStatus.Killed, Reused: false }).ShouldBe(killed),
            () => picked.Count(m => m.Reused).ShouldBe(others),
            () => picked.Where(m => m.Status != MutantStatus.Killed).CountBy(m => m.Status).ShouldAllBe(g => g.Value == others),
            () => picked.Select(m => m.Status).Distinct().Order().ShouldBe([MutantStatus.Killed, MutantStatus.Survived, MutantStatus.Timeout, MutantStatus.HitLimit, MutantStatus.NoCoverage, MutantStatus.RuntimeError]),
            () => picked.Select(m => m.Id).ShouldBeInOrder());
    }

    [Theory]
    [InlineData(MutantStatus.Killed, MutantStatus.HitLimit, true)]
    [InlineData(MutantStatus.Killed, MutantStatus.Timeout, true)]
    [InlineData(MutantStatus.Survived, MutantStatus.NoCoverage, true)]
    [InlineData(MutantStatus.Survived, MutantStatus.Killed, false)]
    [InlineData(MutantStatus.Survived, MutantStatus.RuntimeError, false)]
    [InlineData(MutantStatus.Timeout, MutantStatus.RuntimeError, false)]
    public void Outcomes_agree_when_the_tests_noticed_the_mutant_in_both_or_in_none(MutantStatus one, MutantStatus other, bool agree)
    {
        VerdictAudit.Agree(one, other).ShouldBe(agree);
        VerdictAudit.Agree(other, one).ShouldBe(agree);
    }

    [Fact]
    public async Task Every_report_names_the_mutants_of_the_audit()
    {
        var audit = new AuditReport(10, [
            new AuditedMutant(1, "Account.cs", 3, "rel.lt-to-le", MutantStatus.Killed, true, MutantStatus.Survived, AuditOutcome.Differs, null),
            new AuditedMutant(2, "Account.cs", 5, "rel.gt-to-ge", MutantStatus.Killed, false, MutantStatus.Killed, AuditOutcome.Agrees, "T"),
        ]);
        MutationReport report = MutationReport.Create("1", default, default, [], testing: new SchedulerResult(1, default, default, 1) { Audit = audit });
        using var json = new MemoryStream();
        await report.WriteAsync(json, Token);
        json.Position = 0;
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement first = document.RootElement.GetProperty("audit").GetProperty("mutants")[0];

        Assert.Multiple(
            () => (first.GetProperty("id").GetInt32(), first.GetProperty("status").GetString(), first.GetProperty("auditStatus").GetString(), first.GetProperty("outcome").GetString()).ShouldBe((1, "Killed", "Survived", "Differs")),
            () => ReportFormats.Markdown(report).ShouldContain("- Account.cs:3  rel.lt-to-le (mutant 1): Killed from an earlier run, but Survived with every test in a fresh process"),
            () => ReportFormats.Html(report, (_, _) => null).ShouldContain("<li>Account.cs:3  rel.lt-to-le"),
            () => ToonReport.Create(report).ShouldContain("1,Killed,true,Survived,Differs"));
    }

    [Fact]
    public void Reports_of_several_runs_add_up()
    {
        static AuditedMutant A(int id) => new(id, "a", 1, "m", MutantStatus.Killed, false, MutantStatus.Killed, AuditOutcome.Agrees, null);

        AuditReport all = AuditReport.Combine([(new AuditReport(10, [A(1)]) { Problem = "P.", LeftOut = ["t"], Milliseconds = 1 }, 0), (null, 5), (new AuditReport(20, [A(1)]) { LeftOut = ["t", "u"], Milliseconds = 2 }, 7)])!;

        Assert.Multiple(
            () => all.Mutants.Select(m => m.Id).ShouldBe([1, 8]),
            () => (all.Percent, all.Problem, all.Milliseconds).ShouldBe((20, "P.", 3)),
            () => all.LeftOut.ShouldBe(["t", "u"]),
            () => AuditReport.Combine([(null, 0)]).ShouldBeNull());
        Should.Throw<ArgumentNullException>(() => AuditReport.Combine(null!));
    }
}

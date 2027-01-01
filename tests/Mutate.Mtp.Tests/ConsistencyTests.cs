using MutateNet.Core;
using MutateNet.CSharp;

namespace MutateNet.Mtp.Tests;

/// <summary>
/// The same code and tests must give the same verdicts every time, whatever the hosts ran before: tests/fixtures/Stateful
/// has code and tests that depend on what an earlier test left in the process.
/// </summary>
public sealed class ConsistencyTests(ConsistencyTests.Fixture sample) : IClassFixture<ConsistencyTests.Fixture>
{
    public sealed class Fixture : IAsyncLifetime
    {
        private readonly string _root = Directory.CreateTempSubdirectory("mutate-mtp-state-").FullName;
        private int _runs;

        public IReadOnlyList<Mutant> Mutants { get; private set; } = [];

        private string MutatedAssembly { get; set; } = "";

        public async ValueTask InitializeAsync()
        {
            string samples = Path.Combine(SampleFixture.FindRepositoryRoot(), "tests", "fixtures");
            await SampleFixture.RunAsync("dotnet", $"build \"{Path.Combine(samples, "Stateful.Tests", "Stateful.Tests.csproj")}\" -c Release -o \"{Path.Combine(_root, "tests-bin")}\" -nologo -v q");
            MutationBuildResult build = await new CSharpLanguageModule().BuildAsync(
                new MutationBuildRequest(Path.Combine(samples, "Stateful", "Stateful.csproj"), Path.Combine(_root, "mutated"), MutationFilter.All),
                CancellationToken.None);
            Assert.Empty(build.Errors);
            MutatedAssembly = build.ArtifactPath!;
            Mutants = build.Mutants;
        }

        public MtpTestRunner NewRunner(int concurrency = 1) => new(new MtpTestRunnerOptions
        {
            TestApplicationPath = Path.Combine(_root, "tests-bin", "Stateful.Tests.dll"),
            MutatedAssemblyPath = MutatedAssembly,
            MutantCount = Mutants.Count,
            WorkingDirectory = Path.Combine(_root, $"work-{Interlocked.Increment(ref _runs)}"),
            Concurrency = concurrency,
        });

        public ValueTask DisposeAsync()
        {
            TestSandbox.TryDeleteDirectory(_root);
            return ValueTask.CompletedTask;
        }
    }

    private int MutantOf(string original, string replacement, bool last = false)
    {
        IEnumerable<Mutant> found = sample.Mutants.Where(m => m.OriginalText == original && m.ReplacementText == replacement);
        return (last ? found.Last() : found.First()).Id;
    }

    [Fact]
    public async Task The_coverage_pass_finds_code_and_tests_that_depend_on_an_earlier_run()
    {
        await using MtpTestRunner runner = sample.NewRunner();

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Contains(MutantOf("20 + 5", "20 - 5"), coverage.ProcessStateMutantIds);
        Assert.DoesNotContain(MutantOf("value * 2", "value / 2"), coverage.ProcessStateMutantIds);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed, t.DisplayName));
        Assert.EndsWith("The_first_ticket_is_one", Assert.Single(coverage.Tests, t => !t.Repeatable).DisplayName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Verdicts_do_not_depend_on_the_number_of_hosts_or_the_order_of_mutants()
    {
        string[] forward = await VerdictsAsync(concurrency: 1, reverse: false);
        string[] backward = await VerdictsAsync(concurrency: 1, reverse: true);
        string[] parallel = await VerdictsAsync(concurrency: 3, reverse: false);

        Assert.Equal(forward, backward);
        Assert.Equal(forward, parallel);
        // Only seen by a process that has not loaded the table yet.
        Assert.Contains("20 + 5 -> 20 - 5: Killed", forward);
        Assert.Contains("s_table ??= Load(); -> {\r\n}: Killed", forward);
        Assert.Contains("s_last + 1 -> s_last - 1: Killed", forward);
        // Only seen by a process that has not looked the price up yet.
        Assert.Contains("value >= 0 -> value > 0: Killed", forward);
        Assert.Contains("s_prices.TryGetValue(item, out int known) -> !(s_prices.TryGetValue(item, out int known)): Killed", forward);
    }

    private async Task<string[]> VerdictsAsync(int concurrency, bool reverse)
    {
        Mutant[] mutants = [.. sample.Mutants.Select(MtpTestRunnerTests.Copy)];
        await using MtpTestRunner runner = sample.NewRunner(concurrency);
        await MutantScheduler.RunAsync(reverse ? [.. mutants.Reverse()] : mutants, runner, new SchedulerOptions { Concurrency = concurrency }, null, TestContext.Current.CancellationToken);
        return [.. mutants.Select(m => $"{m.OriginalText} -> {m.ReplacementText}: {m.Status}")];
    }

    [Theory]
    [InlineData("s_table ??= Load();", "{\r\n}", "vat")]
    [InlineData("s_prices.TryGetValue(item, out int known)", "!(s_prices.TryGetValue(item, out int known))", "pear")]
    public async Task Only_a_fresh_process_shows_a_mutant_that_keeps_a_cache_from_being_filled(string original, string replacement, string tests)
    {
        await using MtpTestRunner runner = sample.NewRunner();
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        string[] covering = [.. coverage.Tests.Where(t => t.DisplayName.Contains(tests, StringComparison.Ordinal)).Select(t => t.TestId)];
        int mutant = MutantOf(original, replacement);

        MutantRunResult warm = await runner.RunMutantAsync(mutant, covering, TimeSpan.FromSeconds(30), freshHost: false, TestContext.Current.CancellationToken);
        MutantRunResult fresh = await runner.RunMutantAsync(mutant, covering, TimeSpan.FromSeconds(30), freshHost: true, TestContext.Current.CancellationToken);

        Assert.Equal(2, covering.Length);
        Assert.Equal((MutantStatus.Survived, MutantStatus.Killed), (warm.Status, fresh.Status));
        // So the engine asks for one.
        Assert.True(sample.Mutants.Single(m => m.Id == mutant).NeedsFreshHost);
    }

    [Fact]
    public async Task Only_a_process_whose_tests_left_the_assertions_alone_shows_a_mutant_in_one()
    {
        await using MtpTestRunner runner = sample.NewRunner();
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        string TestNamed(string name) => coverage.Tests.Single(t => t.DisplayName.EndsWith(name, StringComparison.Ordinal)).TestId;
        string half = TestNamed("Half_of_nothing_is_nothing");
        int mutant = MutantOf("value >= 0", "value > 0");

        // The same host again and again, and one of its tests clears Trace.Listeners.
        await runner.RunMutantAsync(mutant, [TestNamed("Nobody_listens_to_assertions")], TimeSpan.FromSeconds(30), freshHost: false, TestContext.Current.CancellationToken);
        MutantRunResult warm = await runner.RunMutantAsync(mutant, [half], TimeSpan.FromSeconds(30), freshHost: false, TestContext.Current.CancellationToken);
        MutantRunResult fresh = await runner.RunMutantAsync(mutant, [half], TimeSpan.FromSeconds(30), freshHost: true, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Survived, MutantStatus.Killed), (warm.Status, fresh.Status));
        Assert.True(sample.Mutants.Single(m => m.Id == mutant).NeedsFreshHost);
    }

    [Fact]
    public async Task A_mutant_is_not_killed_by_the_state_an_earlier_mutant_left_behind()
    {
        await using MtpTestRunner runner = sample.NewRunner();
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        string adds = coverage.Tests.Single(t => t.DisplayName.EndsWith("Adds_a_code", StringComparison.Ordinal)).TestId;
        string labels = coverage.Tests.Single(t => t.DisplayName.EndsWith("Labels_a_code", StringComparison.Ordinal)).TestId;

        int code = MutantOf("code * 10", "code / 10");
        int label = MutantOf("c >= 10", "c > 10", last: true);

        // 3 / 10 is 0, which stays in the registry and breaks Label for the rest of the process.
        MutantRunResult breaks = await runner.RunMutantAsync(code, [adds], TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        // No registered code is 10, so nothing tells > from >=.
        MutantRunResult next = await runner.RunMutantAsync(label, [labels], TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // The host fails the second test without a mutant too, so that one is judged again at once, in a sound host. The first verdict came from the
        // host that broke, and is in doubt.
        Assert.Equal((MutantStatus.Killed, MutantStatus.Survived), (breaks.Status, next.Status));
        Assert.Equal([code], await runner.FindDoubtfulVerdictsAsync(TestContext.Current.CancellationToken));

        breaks = await runner.RunMutantAsync(code, [adds], TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal(MutantStatus.Killed, breaks.Status);
    }

    [Fact]
    public async Task A_run_stopped_at_its_first_failure_has_ended_before_the_next_mutant_starts()
    {
        await using MtpTestRunner runner = sample.NewRunner();
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        string fast = coverage.Tests.Single(t => t.DisplayName.EndsWith("Twice_doubles", StringComparison.Ordinal)).TestId;
        string slow = coverage.Tests.Single(t => t.DisplayName.EndsWith("Slowly_adds_up", StringComparison.Ordinal)).TestId;

        // The fast test fails while the slow one, which takes a second, is under way.
        MutantRunResult killed = await runner.RunMutantAsync(MutantOf("value * 2", "value / 2"), [fast, slow], TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        // Nothing this run asks for reaches the slow code, so its hit limit only trips when the slow test is still going.
        MutantRunResult next = await runner.RunMutantAsync(MutantOf("total + step", "total - step"), [fast], TimeSpan.FromSeconds(30), freshHost: false, hitLimit: 1, TestContext.Current.CancellationToken);
        await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);
        MutantRunResult later = await runner.RunMutantAsync(MutantOf("total + step", "total - step"), [fast], TimeSpan.FromSeconds(30), freshHost: false, hitLimit: 1, TestContext.Current.CancellationToken);

        Assert.Equal((MutantStatus.Killed, fast), (killed.Status, killed.KillingTestId));
        Assert.Equal(MutantStatus.Survived, next.Status);
        Assert.Equal(MutantStatus.Survived, later.Status);
        Assert.Equal(1, runner.HostsStarted);
    }

    [Fact]
    public async Task With_pauses_the_mutant_or_the_original_code_runs_in_a_process_of_its_own()
    {
        await using MtpTestRunner runner = sample.NewRunner();
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        string[] tests = [coverage.Tests.Single(t => t.DisplayName.EndsWith("Twice_doubles", StringComparison.Ordinal)).TestId];
        int mutant = MutantOf("value * 2", "value / 2");
        int before = runner.HostsStarted;
        MutantRunResult? changed = null, original = null;

        await Should.NotThrowAsync(async () =>
        {
            changed = await runner.RunWithPausesAsync(mutant, tests, TimeSpan.FromSeconds(30), hitLimit: 1000, original: false, TestContext.Current.CancellationToken);
            original = await runner.RunWithPausesAsync(mutant, tests, TimeSpan.FromSeconds(30), hitLimit: 0, original: true, TestContext.Current.CancellationToken);
        });

        Assert.Multiple(
            () => (changed!.Status, changed.KillingTestId).ShouldBe((MutantStatus.Killed, tests[0])),
            () => original!.Status.ShouldBe(MutantStatus.Survived),
            () => runner.HostsStarted.ShouldBe(before + 2));
    }

    [Fact]
    public async Task Failures_still_arriving_from_a_stopped_run_are_not_counted_for_the_next_mutant()
    {
        await using MtpTestRunner runner = sample.NewRunner();
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        string[] cases = [.. coverage.Tests.Where(t => t.DisplayName.Contains("A_positive_value_stays", StringComparison.Ordinal)).Select(t => t.TestId)];
        int failsAll = MutantOf("value > 0", "false");
        int equivalent = MutantOf("value > 0", "value >= 0");
        Assert.Equal(60, cases.Length);

        // The first failure stops the run while the other 59 are on their way.
        var wrong = new List<string>();
        for (int i = 0; i < 100; i++)
        {
            MutantRunResult killed = await runner.RunMutantAsync(failsAll, cases, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            MutantRunResult survived = await runner.RunMutantAsync(equivalent, cases, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            if ((killed.Status, survived.Status) != (MutantStatus.Killed, MutantStatus.Survived))
            {
                wrong.Add($"{i}: {killed.Status}, {survived.Status} after {survived.Duration.TotalMilliseconds:0.00} ms");
            }
        }

        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData(10, 0, 0)] // No test has finished: stuck.
    [InlineData(10, 9, 9)] // One just did: slow, so the limit starts again from there.
    [InlineData(18, 9, 1)]
    [InlineData(19, 9, 0)]
    [InlineData(29, 28, 1)] // Three times the limit is the end.
    [InlineData(30, 29, 0)]
    public void A_run_at_its_time_limit_goes_on_only_while_its_tests_finish(int elapsed, int lastResult, int extra)
    {
        Assert.Equal(TimeSpan.FromSeconds(extra), MtpHost.ExtraTime(TimeSpan.FromSeconds(elapsed), TimeSpan.FromSeconds(lastResult), TimeSpan.FromSeconds(10)));
    }
}

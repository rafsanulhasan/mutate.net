using MutateNet.Testing;
using MutateNet.Core;
using MutateNet.Mtp.Dependencies;

namespace MutateNet.Mtp.Tests;

/// <summary>The runner's own decisions, on hosts in this process.</summary>
public sealed class MtpTestRunnerUnitTests : IDisposable
{
    private static readonly TimeSpan s_long = TimeSpan.FromMinutes(5);
    private readonly FakeOutput _output = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _output.Dispose();

    private MtpTestRunnerOptions Options(int concurrency = 1, int? maxConcurrency = null, string? filter = null, Func<DiscoveredTest, bool>? leaveOut = null, int? batchSize = null,
        RunTimings? timings = null, List<CoverageProgress>? progress = null, ITestDependencies? fingerprints = null, bool vary = false, TimeSpan? coverageTimeout = null,
        long? seed = null, List<PropertyTestInputsResult>? inputs = null, bool keep = false, string? mutated = null, IReadOnlyList<string>? more = null, Action? onProgress = null, Precompiler? precompiler = null, HostMemory? memory = null, LoopGuards? guards = null, int mutants = 5, TimeSpan? firstRunTimeout = null) => new()
        {
            TestApplicationPath = _output.Application,
            MutatedAssemblyPath = mutated ?? (more is null ? _output.Mutated : null),
            MutatedAssemblyPaths = more ?? [],
            MutantCount = mutants,
            WorkingDirectory = _output.Work,
            Concurrency = concurrency,
            MaxConcurrency = maxConcurrency,
            TestFilter = filter is null ? null : TestFilter.Parse(filter),
            LeaveOut = leaveOut,
            CoverageBatchSize = batchSize,
            Timings = timings,
            CoverageProgress = progress is null ? onProgress is null ? null : _ => onProgress() : p =>
            {
                lock (progress)
                {
                    progress.Add(p);
                }
            },
            Dependencies = fingerprints is null ? null : Task.FromResult<ITestDependencies?>(fingerprints),
            HitCountsVary = vary,
            CoverageTimeout = coverageTimeout ?? s_long,
            FirstRunTimeout = firstRunTimeout ?? s_long,
            PropertySeed = seed,
            PropertyInputsFixed = inputs is null ? null : inputs.Add,
            KeepWorkingDirectory = keep,
            Precompiler = precompiler,
            Guards = guards,
            // Not that of this machine: the hosts and their process ids are made up.
            Memory = memory ?? new Memory().Shared,
        };

    /// <summary>What says that the tests, in the order they ran, have these fingerprints.</summary>
    private static ITestDependencies Fingerprints(params string?[] marks)
    {
        ITestDependencies dependencies = Substitute.For<ITestDependencies>();
        dependencies.Fingerprints(null!, null!, null!, null!).ReturnsForAnyArgs(marks);
        return dependencies;
    }

    /// <summary>A machine with room for as many hosts as <see cref="Room"/> says, or any number.</summary>
    private sealed class Memory
    {
        private const long Megabyte = 1024 * 1024;

        public Memory() => Shared = new HostMemory(() => Total == 0 ? default : new MemoryUse((Used + (Running * 100)) * Megabyte, Total * Megabyte), _ => 100 * Megabyte, () => Kills, _ => { }, TimeProvider.System);

        public HostMemory Shared { get; }

        public long Total { get; set; }

        public long Used { get; set; }

        public long Kills { get; set; }

        private int Running => Shared.Running;

        /// <summary>Room for this many hosts beside what must stay free.</summary>
        public static Memory For(int hosts) => new() { Total = 10_000, Used = 10_000 - 512 - (hosts * 100) };
    }

    private static MtpTestRunner NewRunner(MtpTestRunnerOptions options, ITestPlatforms platforms) => new(options, platforms, new SteppingTime(TimeSpan.FromSeconds(1)));

    [Fact]
    public async Task The_timings_tell_how_many_assemblies_were_compiled()
    {
        var timings = new RunTimings();
        var none = new Precompiler(_output.Work, Path.Combine(_output.Work, "no-dotnet"), _output.Work, long.MaxValue, TimeProvider.System);
        await using MtpTestRunner runner = NewRunner(Options(timings: timings, precompiler: none), new FakePlatforms(new FakeTest("a")));

        await runner.RunCoveragePassAsync(Token);

        (timings["precompile"]!.Count, timings["precompile"]!.Note).ShouldBe((1, "0 assemblies"));
    }

    /// <summary>Tests in classes of their own, "a1" in "a", that need a value: the first in a process makes it, which runs the code of mutants 1 to 100.</summary>
    private static FakeTest NeedsValue(string id, Func<FakeHost, TestOutcome>? first = null) => new(id, Runs: host =>
    {
        if (host.State.Add("value"))
        {
            for (int mutant = 1; mutant <= 100; mutant++)
            {
                host.Hit(mutant, 1);
            }

            return first?.Invoke(host) ?? TestOutcome.Passed;
        }

        return TestOutcome.Passed;
    })
    {
        Discovered = new DiscoveredTest(id, id, ClassName: id[..1], MethodName: id),
    };

    /// <summary>A runner whose clock counts a second for each test, and one for the start of each process.</summary>
    private MtpTestRunner RunnerWithSlowTests(FakePlatforms platforms)
    {
        var time = new SteppingTime(TimeSpan.FromSeconds(1));
        platforms.Configure = h => h.AfterEachTest = _ =>
        {
            time.GetTimestamp();
            return Task.CompletedTask;
        };
        return new MtpTestRunner(Options(mutants: 200), platforms, time);
    }

    private static FakeTest NeedsNothing(string id) => new(id) { Discovered = new DiscoveredTest(id, id, ClassName: id[..1], MethodName: id) };

    [Theory]
    [InlineData(100, 7, "a1,a2,b1")] // all at once to see what can be saved, then 6 tests, each in a process
    [InlineData(20, 5, "a1,a2,a3,b1,b2")] // all at once, one to see what it costs, then 3 classes
    [InlineData(10, 2, null)] // not worth it
    [InlineData(9, 0, null)] // nor worth a look
    public async Task A_new_process_for_each_test_or_class_tells_which_tests_need_a_value(int mutants, int processes, string? expected)
    {
        var platforms = new FakePlatforms(NeedsValue("a1"), NeedsValue("a2"), NeedsNothing("a3"), NeedsValue("b1"), NeedsNothing("b2"), NeedsNothing("c1"));
        await using MtpTestRunner runner = RunnerWithSlowTests(platforms);
        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        int before = platforms.Hosts.Count;

        IReadOnlyDictionary<int, IReadOnlySet<string>> found = await runner.FindTestsInNewProcessAsync([.. Enumerable.Range(1, mutants), 150], Token);

        Assert.Multiple(
            () => coverage.Tests.Count(t => t.CoveredMutantIds.Contains(1)).ShouldBe(1),
            () => (platforms.Hosts.Count - before).ShouldBe(processes),
            () => platforms.Hosts.Skip(before).ShouldAllBe(h => h.Disposed),
            () => found.Keys.Order().ShouldBe(expected is null ? [] : Enumerable.Range(1, mutants)),
            () => found.Values.Select(t => string.Join(',', t.Order(StringComparer.Ordinal))).Distinct().ShouldBe(expected is null ? [] : [expected]));
    }

    [Fact]
    public async Task Tests_that_take_no_longer_than_the_start_of_a_process_are_not_worth_a_search()
    {
        // Each mutant has a new process in any case, so leaving tests out would save next to nothing.
        var platforms = new FakePlatforms(NeedsValue("a1"), NeedsNothing("a2"), NeedsNothing("b1"));
        await using MtpTestRunner runner = NewRunner(Options(mutants: 200), platforms);
        await runner.RunCoveragePassAsync(Token);
        int before = platforms.Hosts.Count;

        IReadOnlyDictionary<int, IReadOnlySet<string>> found = await runner.FindTestsInNewProcessAsync([.. Enumerable.Range(1, 100)], Token);

        Assert.Multiple(
            () => found.ShouldBeEmpty(),
            () => (platforms.Hosts.Count - before).ShouldBe(2));
    }

    [Theory]
    [InlineData("fails")]
    [InlineData("crashes")]
    [InlineData("is not found")]
    public async Task A_test_that_does_not_pass_in_a_process_of_its_own_counts_for_every_mutant(string how)
    {
        // "b1" needs what "a1" sets up.
        var platforms = new FakePlatforms(NeedsValue("a1"), new FakeTest("b1", Runs: host => host.State.Contains("value") ? TestOutcome.Passed : how switch
        {
            "fails" => TestOutcome.Failed,
            "crashes" => throw new HostFailedException("crashed"),
            _ => null,
        }), NeedsNothing("c1"));
        await using MtpTestRunner runner = RunnerWithSlowTests(platforms);
        await runner.RunCoveragePassAsync(Token);

        IReadOnlyDictionary<int, IReadOnlySet<string>> found = await runner.FindTestsInNewProcessAsync([.. Enumerable.Range(1, 100)], Token);

        found[1].Order().ShouldBe(["a1", "b1"]);
    }

    [Fact]
    public async Task A_mutant_that_only_runs_with_what_an_earlier_test_left_needs_every_test()
    {
        var platforms = new FakePlatforms(NeedsValue("a1"), new FakeTest("b1", Runs: host =>
        {
            host.Hit(151, 1);
            host.Hit(150, host.State.Add("seen") ? 0 : 1);
            return TestOutcome.Passed;
        }));
        await using MtpTestRunner runner = RunnerWithSlowTests(platforms);
        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        IReadOnlyDictionary<int, IReadOnlySet<string>> found = await runner.FindTestsInNewProcessAsync([.. Enumerable.Range(1, 100), 150], Token);

        Assert.Multiple(
            () => coverage.ProcessStateMutantIds.ShouldContain(150),
            () => found.ShouldContainKey(1),
            () => found.ShouldNotContainKey(150));
    }

    [Fact]
    public async Task The_search_ends_when_it_takes_longer_than_expected()
    {
        // Only the clock can tell: from the third new process on each takes an hour.
        var time = new SteppingTime(TimeSpan.FromSeconds(1));
        int slowFrom = int.MaxValue;
        var platforms = new FakePlatforms([.. Enumerable.Range(1, 9).Select(i => NeedsValue($"a{i}"))]) { Configure = h => h.AfterEachTest = _ =>
        {
            for (int i = 0; i < (h.ProcessId - 100 > slowFrom ? 3600 : 1); i++)
            {
                time.GetTimestamp();
            }

            return Task.CompletedTask;
        } };
        await using var runner = new MtpTestRunner(Options(mutants: 200), platforms, time);
        await runner.RunCoveragePassAsync(Token);
        int before = platforms.Hosts.Count;
        slowFrom = before + 2;

        IReadOnlyDictionary<int, IReadOnlySet<string>> found = await runner.FindTestsInNewProcessAsync([.. Enumerable.Range(1, 100)], Token);

        Assert.Multiple(
            () => (platforms.Hosts.Count - before).ShouldBe(3),
            () => found[1].Count.ShouldBe(9));
    }

    /// <summary>A mutated assembly of a Debug or a Release build.</summary>
    private void CompileMutated(bool debug) => StandIns.Compile(_output.Mutated, debug
        ? "[assembly: System.Diagnostics.Debuggable(System.Diagnostics.DebuggableAttribute.DebuggingModes.DisableOptimizations)] public class Cart { }"
        : "public class Cart { }");

    private static bool RunsAsBuilt(FakeHost host) => SandboxAssembly.IsNotOptimized(Path.Combine(Path.GetDirectoryName(host.TestApplication)!, "Shop.dll"));

    [Theory]
    [InlineData(true, true, false, 2, true)] // the test sees that the code is optimized
    [InlineData(true, true, true, 2, true)]
    [InlineData(true, false, false, 1, false)]
    [InlineData(true, false, true, 1, false)]
    [InlineData(false, true, false, 1, false)] // a Release build is optimized anyway, so the test fails for real
    public async Task Code_that_fails_a_test_once_it_is_optimized_runs_as_it_was_built(bool debug, bool sees, bool guards, int hosts, bool asBuilt)
    {
        CompileMutated(debug);
        var platforms = new FakePlatforms(new FakeTest("a", new() { [1] = 1 }, host => (sees && !RunsAsBuilt(host)) || host.ActiveMutant == 1 ? TestOutcome.Failed : TestOutcome.Passed));
        await using MtpTestRunner runner = NewRunner(Options(guards: guards ? new LoopGuards(5) : null), platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        bool last = RunsAsBuilt(platforms.Hosts[^1]);
        MutantRunResult killed = await runner.RunMutantAsync(1, ["a"], s_long, Token);

        Assert.Multiple(
            () => coverage.Tests.ShouldHaveSingleItem().Passed.ShouldBe(debug || !sees),
            () => platforms.Hosts.Count(h => h.MutantAtStart == 0).ShouldBe(hosts),
            () => platforms.Hosts.Take(hosts - 1).ShouldAllBe(h => h.Disposed),
            () => last.ShouldBe(asBuilt),
            () => killed.Status.ShouldBe(MutantStatus.Killed));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task A_kill_is_in_doubt_after_a_crash_unless_its_test_passed_since(bool passedSince, int inDoubt)
    {
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1), new FakeTest("b", new() { [2] = 1, [3] = 1 }));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        await runner.RunMutantAsync(1, ["a"], s_long, Token);

        await runner.RunMutantAsync(2, passedSince ? ["a", "b"] : ["b"], s_long, Token);
        platforms.Hosts.Single().BeforeRun = _ => throw new HostFailedException("crashed");
        await runner.RunMutantAsync(3, ["b"], s_long, Token);
        IReadOnlyCollection<int> doubtful = await runner.FindDoubtfulVerdictsAsync(Token);

        doubtful.Count(id => id == 1).ShouldBe(inDoubt);
    }

    [Fact]
    public async Task What_a_test_says_when_it_fails_without_a_mutant_is_kept()
    {
        await using MtpTestRunner runner = NewRunner(Options(), new FakePlatforms(
            new FakeTest("fails", Runs: _ => TestOutcome.Failed) { Message = "expected 5" },
            new FakeTest("passes") { Message = "a warning" }));

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        coverage.Tests.OrderBy(t => t.TestId, StringComparer.Ordinal).Select(t => (t.Passed, t.FailureMessage)).ShouldBe([(false, "expected 5"), (true, null)]);
    }

    // "first" passes only until "second" has run in the same process, as tests do that share static settings.
    private static FakeTest[] InOrder(int killedByFirst) =>
    [
        new("first", new() { [1] = 1, [2] = 1 }, host => host.State.Contains("changed") || host.ActiveMutant == killedByFirst ? TestOutcome.Failed : TestOutcome.Passed),
        new("second", new() { [1] = 1, [2] = 1 }, host => { host.State.Add("changed"); return TestOutcome.Passed; }),
    ];

    private static string[] RunsWith(FakePlatforms platforms, int from) => [.. platforms.Hosts.Skip(from).Select(h => string.Join(" ", h.Runs.Select(r => $"{r.Mutant}:{r.Tests}")))];

    [Fact]
    public async Task A_test_that_fails_after_another_one_without_a_mutant_too_kills_nothing()
    {
        var platforms = new FakePlatforms(InOrder(killedByFirst: 2));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        int before = platforms.Hosts.Count;
        TestStage[] stages = [new(["second"], s_long), new(["first"], s_long)];

        StagedRunResult survived = await runner.RunMutantInStagesAsync(1, stages, hitLimit: 0, Token);
        StagedRunResult killed = await runner.RunMutantInStagesAsync(2, stages, hitLimit: 0, Token);

        Assert.Multiple(
            () => (survived.Result.Status, survived.Result.KillingTestId, survived.StagesRun).ShouldBe((MutantStatus.Survived, null, 2)),
            () => (killed.Result.Status, killed.Result.KillingTestId).ShouldBe((MutantStatus.Killed, "first")),
            // The mutant, every test without one, the first run without it, twice, and the project's own order. The next mutant takes that at once.
            () => RunsWith(platforms, before).ShouldBe(["1:second 1:first", "0:first,second", "0:second 0:first", "0:second 0:first", "1:first,second", "2:first,second"]));
    }

    // In the project "hides" runs before "victim", which then passes with every mutant but the first. It does not reach a mutant itself.
    private static FakeTest[] Hidden() =>
    [
        .. InOrder(killedByFirst: 99),
        new("hides", Runs: host => { host.State.Add("hidden"); return TestOutcome.Passed; }),
        new("victim", Enumerable.Range(1, 20).ToDictionary(i => i, _ => 1), host => host.ActiveMutant == 1 || (host.ActiveMutant > 1 && !host.State.Contains("hidden")) ? TestOutcome.Failed : TestOutcome.Passed),
        .. Enumerable.Range(0, 6).Select(i => new FakeTest($"other{i}", Enumerable.Range(1, 20).ToDictionary(i => i, _ => 1))),
    ];

    [Fact]
    public async Task A_kill_with_fewer_tests_has_to_hold_in_the_projects_own_order()
    {
        var platforms = new FakePlatforms(Hidden());
        await using MtpTestRunner runner = NewRunner(Options(mutants: 30), platforms);
        await runner.RunCoveragePassAsync(Token);
        // "first" shows that the order matters.
        await runner.RunMutantInStagesAsync(20, [new(["second"], s_long), new(["first"], s_long)], hitLimit: 0, Token);
        int before = platforms.Hosts.Count;

        StagedRunResult survived = await runner.RunMutantInStagesAsync(2, [new(["other0", "victim"], s_long)], hitLimit: 0, Token);
        StagedRunResult killed = await runner.RunMutantInStagesAsync(1, [new(["other0", "victim"], s_long)], hitLimit: 0, Token);

        const string All = "first,second,hides,victim,other0,other1,other2,other3,other4,other5";
        Assert.Multiple(
            () => (survived.Result.Status, survived.StagesRun).ShouldBe((MutantStatus.Survived, 1)),
            () => (killed.Result.Status, killed.Result.KillingTestId).ShouldBe((MutantStatus.Killed, "victim")),
            () => RunsWith(platforms, before).ShouldBe(["2:victim,other0", $"2:{All}", "1:victim,other0", $"1:{All}", $"0:{All}"]));
    }

    [Fact]
    public async Task A_likely_killer_that_kills_only_without_the_tests_before_it_puts_its_kills_in_doubt()
    {
        var platforms = new FakePlatforms(Hidden());
        await using MtpTestRunner runner = NewRunner(Options(mutants: 30), platforms);
        await runner.RunCoveragePassAsync(Token);
        await runner.RunMutantInStagesAsync(20, [new(["second"], s_long), new(["first"], s_long)], hitLimit: 0, Token);
        TestStage[] stages = [new(["victim"], s_long), new(["other0", "other1", "other2", "other3", "other4", "other5"], s_long)];
        var verdicts = new List<MutantStatus>();

        // The first kill holds, and speaks for the next ones until the eighth.
        for (int mutant = 1; mutant <= 9; mutant++)
        {
            verdicts.Add((await runner.RunMutantInStagesAsync(mutant, stages, hitLimit: 0, Token)).Result.Status);
        }

        IReadOnlyCollection<int> doubtful = await runner.FindDoubtfulVerdictsAsync(Token);
        MutantRunResult again = await runner.RunMutantAsync(3, ["victim"], s_long, freshHost: true, Token);

        Assert.Multiple(
            () => verdicts.ShouldBe([.. Enumerable.Repeat(MutantStatus.Killed, 7), MutantStatus.Survived, MutantStatus.Survived]),
            () => doubtful.ShouldBe([1, 2, 3, 4, 5, 6, 7]),
            () => again.Status.ShouldBe(MutantStatus.Survived));
    }

    [Theory]
    [InlineData(5, "0:first,second,t00,t01,t02,t03,t04,t05")] // the first request
    [InlineData(9, "0:first,second,t00,t01,t02,t03,t04,t05 0:t06,t07,t08,t09,t10,t11,t12,t13,t14,t15,t16,t17,t18,t19")]
    public async Task On_VSTest_a_kill_is_checked_without_the_tests_that_came_after_it(int killer, string check)
    {
        FakeTest[] others = [.. Enumerable.Range(0, 20).Select(i => new FakeTest($"t{i:D2}", new() { [2] = 1 }, host => host.ActiveMutant == 2 && i == killer ? TestOutcome.Failed : TestOutcome.Passed))];
        var platforms = new FakePlatforms([.. InOrder(killedByFirst: 9), .. others]) { IsVsTest = true };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        await runner.RunMutantInStagesAsync(1, [new(["second"], s_long), new(["first"], s_long)], hitLimit: 0, Token);
        int before = platforms.Hosts.Count;

        StagedRunResult result = await runner.RunMutantInStagesAsync(2, [new(["first", "second", .. others.Select(t => t.Id)], s_long)], hitLimit: 0, Token);

        Assert.Multiple(
            () => (result.Result.Status, result.Result.KillingTestId).ShouldBe((MutantStatus.Killed, $"t{killer:D2}")),
            () => RunsWith(platforms, before)[1..].ShouldBe([check]));
    }

    [Fact]
    public async Task Likely_killers_still_run_first_in_a_project_that_needs_its_own_order()
    {
        FakeTest[] others = [.. Enumerable.Range(0, 6).Select(i => new FakeTest($"other{i}", new() { [1] = 1, [2] = 1 }, host => host.ActiveMutant == 2 && i == 5 ? TestOutcome.Failed : TestOutcome.Passed))];
        var platforms = new FakePlatforms([.. InOrder(killedByFirst: 9), .. others]);
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        await runner.RunMutantInStagesAsync(1, [new(["second"], s_long), new(["first"], s_long)], hitLimit: 0, Token);
        int before = platforms.Hosts.Count;

        StagedRunResult quick = await runner.RunMutantInStagesAsync(2, Stages("other5"), hitLimit: 0, Token);
        StagedRunResult late = await runner.RunMutantInStagesAsync(2, Stages("other4"), hitLimit: 0, Token);

        Assert.Multiple(
            () => (quick.Result.Status, quick.Result.KillingTestId, quick.StagesRun).ShouldBe((MutantStatus.Killed, "other5", 1)),
            () => (late.Result.Status, late.Result.KillingTestId).ShouldBe((MutantStatus.Killed, "other5")),
            // The likely killer and its check, then its first kill once more after all that comes before it in the project, with the check of that.
            () => RunsWith(platforms, before)[..2].ShouldBe(["2:other5", "0:other5"]),
            () => RunsWith(platforms, before)[2].ShouldStartWith("2:first,second,other0"),
            () => RunsWith(platforms, before)[3].ShouldStartWith("0:first,second,other0"),
            // Then a likely killer that kills nothing, and everything in the project's order.
            () => RunsWith(platforms, before)[4].ShouldBe("2:other4"),
            () => RunsWith(platforms, before)[5].ShouldStartWith("2:first,second,other0"),
            () => platforms.Hosts.Count.ShouldBe(before + 6));

        static TestStage[] Stages(string likely) =>
            [new([likely], s_long), new([.. new[] { "second", "first", "other0", "other1", "other2", "other3", "other4", "other5" }.Where(t => t != likely)], s_long)];
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_mutant_that_survived_in_a_warm_process_is_in_doubt_when_tests_depend_on_their_order(bool dependsOnOrder)
    {
        // "sets" fills static settings that stay, so mutant 1 changes nothing after the coverage pass; 3 runs once per process.
        var platforms = new FakePlatforms(
            new FakeTest("reads", new() { [1] = 1 }, host => dependsOnOrder && host.State.Contains("sorted") ? TestOutcome.Failed : TestOutcome.Passed),
            new FakeTest("sets", new() { [1] = 1 }, host =>
            {
                bool first = host.State.Add("set");
                host.Hit(3, first ? 1 : 0);
                return host.ActiveMutant == 1 && first ? TestOutcome.Failed : TestOutcome.Passed;
            }),
            new FakeTest("a", new() { [2] = 1 }, host => { host.State.Add("sorted"); return TestOutcome.Passed; }));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult warm = await runner.RunMutantAsync(1, ["sets"], s_long, freshHost: false, Token);
        IReadOnlyCollection<int> before = runner.UncheckedVerdicts;
        IReadOnlyCollection<int> doubtful = await runner.FindDoubtfulVerdictsAsync(Token);
        IReadOnlyCollection<int> after = runner.UncheckedVerdicts;
        MutantRunResult again = await runner.RunMutantAsync(1, ["sets"], s_long, freshHost: false, Token);

        Assert.Multiple(
            () => warm.Status.ShouldBe(MutantStatus.Survived),
            () => before.ShouldBe([1]),
            () => doubtful.ShouldBe(dependsOnOrder ? [1] : []),
            () => after.ShouldBe(dependsOnOrder ? [1] : []),
            () => again.Status.ShouldBe(dependsOnOrder ? MutantStatus.Killed : MutantStatus.Survived));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)] // once proves nothing: the machine was busy, say
    [InlineData(2, true)]
    public async Task A_test_needs_the_projects_order_only_when_it_fails_twice_in_another_one(int failures, bool needsOrder)
    {
        int left = 0;
        var platforms = new FakePlatforms(
            new FakeTest("a", new() { [1] = 1 }, host =>
            {
                host.Hit(3, host.State.Add("set") ? 1 : 0);
                return TestOutcome.Passed;
            }),
            new FakeTest("b", new() { [2] = 1 }, _ => left-- > 0 ? TestOutcome.Failed : TestOutcome.Passed));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        await runner.RunMutantAsync(1, ["a"], s_long, Token);
        left = failures;

        IReadOnlyCollection<int> doubtful = await runner.FindDoubtfulVerdictsAsync(Token);

        doubtful.ShouldBe(needsOrder ? [1] : []);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task A_killer_that_fails_once_without_the_mutant_does_not_make_the_order_matter(int failures, bool needsOrder)
    {
        int left = failures;
        // "kills" fails only alone in its process, which no run of every test shows.
        var platforms = new FakePlatforms(
            new FakeTest("arranges", new() { [1] = 1 }, host =>
            {
                host.State.Add("warm");
                host.Hit(3, host.State.Add("set") ? 1 : 0);
                return TestOutcome.Passed;
            }),
            new FakeTest("kills", new() { [2] = 1 }, host => host.ActiveMutant == 2 || (host.MutantAtStart == 0 && !host.State.Contains("warm") && host.ProcessId > 101 && left-- > 0) ? TestOutcome.Failed : TestOutcome.Passed));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        await runner.RunMutantAsync(1, ["arranges"], s_long, Token);

        StagedRunResult killed = await runner.RunMutantInStagesAsync(2, [new(["kills"], s_long)], hitLimit: 0, Token);
        IReadOnlyCollection<int> doubtful = await runner.FindDoubtfulVerdictsAsync(Token);

        Assert.Multiple(
            // Judged in the project's own order either way.
            () => (killed.Result.Status, killed.Result.KillingTestId).ShouldBe((MutantStatus.Killed, "kills")),
            () => platforms.Hosts.ShouldContain(h => h.MutantAtStart == 2 && h.Runs[0].Tests == "arranges,kills"),
            () => doubtful.ShouldBe(needsOrder ? [1] : []));
    }

    [Fact]
    public async Task A_kill_in_doubt_is_not_judged_again_in_a_used_process_when_tests_depend_on_their_order()
    {
        // Mutant 1 is killed in a process that mutant 2 then ends. What mutant 4 leaves behind in the next one would hide it there.
        var platforms = new FakePlatforms(
            new FakeTest("reads", new() { [2] = 1, [4] = 1 }, host => host.State.Contains("sorted") ? TestOutcome.Failed : TestOutcome.Passed),
            new FakeTest("finds", new() { [1] = 1 }, host =>
            {
                host.Hit(3, host.State.Add("set") ? 1 : 0);
                return host.ActiveMutant == 1 && !host.State.Contains("hidden") ? TestOutcome.Failed : TestOutcome.Passed;
            }),
            new FakeTest("arranges", new() { [4] = 1 }, host => { host.State.Add(host.ActiveMutant == 4 ? "hidden" : "sorted"); return TestOutcome.Passed; }))
        {
            Configure = h => h.BeforeRun = host => host.ActiveMutant == 2 ? Task.Delay(Timeout.Infinite, Token) : Task.CompletedTask,
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult killed = await runner.RunMutantAsync(1, ["finds"], s_long, freshHost: false, Token);
        MutantRunResult hung = await runner.RunMutantAsync(2, ["reads"], TimeSpan.FromMilliseconds(200), freshHost: false, Token);
        await runner.RunMutantAsync(4, ["arranges"], s_long, freshHost: false, Token);
        IReadOnlyCollection<int> doubtful = await runner.FindDoubtfulVerdictsAsync(Token);
        MutantRunResult again = await runner.RunMutantAsync(1, ["finds"], s_long, freshHost: false, Token);

        Assert.Multiple(
            () => killed.Status.ShouldBe(MutantStatus.Killed),
            () => hung.Status.ShouldBe(MutantStatus.Timeout),
            () => doubtful.ShouldBe([1, 4]),
            () => again.Status.ShouldBe(MutantStatus.Killed));
    }

    [Theory]
    [InlineData(true, MutantStatus.RuntimeError)]
    [InlineData(false, MutantStatus.Survived)]
    public async Task A_mutant_whose_process_crashes_after_another_mutant_ran_there_gets_a_process_of_its_own(bool itself, MutantStatus status)
    {
        var platforms = new FakePlatforms(new FakeTest("a", new() { [1] = 1, [2] = 1 }));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        await runner.RunMutantAsync(1, ["a"], s_long, Token);
        TestHostCrash(platforms.Hosts.Single());
        platforms.Configure = host =>
        {
            if (itself)
            {
                TestHostCrash(host);
            }
        };

        MutantRunResult result = await runner.RunMutantAsync(2, ["a"], s_long, Token);

        Assert.Multiple(
            () => result.Status.ShouldBe(status),
            () => platforms.Hosts.Count.ShouldBe(itself ? 3 : 2));

        static void TestHostCrash(FakeHost host) => host.BeforeRun = _ => throw new HostFailedException("crashed");
    }

    [Theory]
    [InlineData("passes", 1)]
    [InlineData("crashes", 2)]
    [InlineData("hangs", 2)]
    public async Task What_an_earlier_mutant_left_for_one_test_does_not_kill_the_next_mutant(string then, int processesLeftAlone)
    {
        // Mutant 1 puts a dirty object in a pool. The first test after it takes the object out and fails; from then on nothing is wrong.
        var platforms = new FakePlatforms(
            new FakeTest("a", new() { [1] = 1, [2] = 1, [3] = 1 }, host => host.State.Remove("dirty") || host.ActiveMutant == 3 ? TestOutcome.Failed : TestOutcome.Passed),
            new FakeTest("leaves", new() { [1] = 1 }, host =>
            {
                // The pool makes its object once per process.
                host.Hit(4, host.State.Add("pool") ? 1 : 0);
                if (host.ActiveMutant == 1)
                {
                    host.State.Add("dirty");
                }

                return TestOutcome.Passed;
            }));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        FakeHost warm = platforms.Hosts.Single();

        MutantRunResult leaves = await runner.RunMutantAsync(1, ["leaves"], s_long, Token);
        int runs = warm.Runs.Count;
        warm.BeforeRun = host => host.Runs.Count <= runs + 1 || then == "passes" ? Task.CompletedTask
            : then == "crashes" ? throw new HostFailedException("crashed")
            : Task.Delay(Timeout.Infinite, Token);
        MutantRunResult next = await runner.RunMutantAsync(2, ["a"], TimeSpan.FromMilliseconds(500), Token);
        warm.BeforeRun = _ => Task.CompletedTask;
        MutantRunResult real = await runner.RunMutantAsync(3, ["a"], s_long, Token);

        Assert.Multiple(
            () => leaves.Status.ShouldBe(MutantStatus.Survived),
            () => next.Status.ShouldBe(MutantStatus.Survived),
            () => real.Status.ShouldBe(MutantStatus.Killed),
            () => platforms.Hosts.Count(h => h.MutantAtStart == 2).ShouldBe(1),
            () => platforms.Hosts.Count(h => h.MutantAtStart == 0).ShouldBe(processesLeftAlone),
            () => warm.Disposed.ShouldBe(then != "passes"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_an_earlier_mutant_left_until_another_test_cleans_it_up_does_not_kill_the_next_mutant(bool cleans)
    {
        // Mutant 1 leaves a mapping in a static cache. The test "a" fails with it each time, with a mutant or without one, until "cleans" has run.
        var platforms = new FakePlatforms(
            new FakeTest("a", new() { [1] = 1, [2] = 1, [3] = 1 }, host => host.State.Contains("mapping") || host.ActiveMutant == 3 ? TestOutcome.Failed : TestOutcome.Passed),
            new FakeTest("leaves", new() { [1] = 1 }, host =>
            {
                host.Hit(4, host.State.Add("cache") ? 1 : 0);
                if (host.ActiveMutant == 1)
                {
                    host.State.Add("mapping");
                }

                return TestOutcome.Passed;
            }),
            new FakeTest("cleans", new() { [5] = 1 }, host =>
            {
                host.State.Remove("mapping");
                return TestOutcome.Passed;
            }));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult leaves = await runner.RunMutantAsync(1, ["leaves"], s_long, Token);
        MutantRunResult next = await runner.RunMutantAsync(2, ["a"], s_long, Token);
        if (cleans)
        {
            await runner.RunMutantAsync(5, ["cleans"], s_long, Token);
        }

        MutantRunResult real = await runner.RunMutantAsync(3, ["a"], s_long, Token);

        Assert.Multiple(
            () => leaves.Status.ShouldBe(MutantStatus.Survived),
            () => next.Status.ShouldBe(MutantStatus.Survived),
            () => real.Status.ShouldBe(MutantStatus.Killed),
            () => platforms.Hosts[0].Disposed.ShouldBeTrue());
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 2)]
    public async Task A_kill_is_repeated_only_where_the_code_keeps_state_and_another_mutant_ran_before(bool keepsState, int runs)
    {
        var platforms = new FakePlatforms(new FakeTest("a", new() { [1] = 1, [2] = 1 }, host =>
        {
            host.Hit(3, host.State.Add("pool") || !keepsState ? 1 : 0);
            return host.ActiveMutant is 1 or 2 ? TestOutcome.Failed : TestOutcome.Passed;
        }));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult first = await runner.RunMutantAsync(1, ["a"], s_long, Token);
        MutantRunResult second = await runner.RunMutantAsync(2, ["a"], s_long, Token);

        Assert.Multiple(
            () => first.Status.ShouldBe(MutantStatus.Killed),
            () => second.Status.ShouldBe(MutantStatus.Killed),
            () => platforms.Hosts.Single().Runs.Count(r => r.Mutant != 0).ShouldBe(runs));
    }

    [Theory]
    [InlineData(1, true, MutantStatus.Killed)]
    [InlineData(1, false, MutantStatus.Killed)]
    [InlineData(2, true, MutantStatus.RuntimeError)]
    [InlineData(2, false, MutantStatus.RuntimeError)]
    public async Task A_test_process_that_fails_once_says_nothing_about_the_mutant(int failures, bool freshHost, MutantStatus status)
    {
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        int failed = 0;
        void MayFail(FakeHost host) => host.BeforeRun = h => h.ActiveMutant == 1 && failed++ < failures ? throw new HostFailedException("gone") : Task.CompletedTask;
        platforms.Hosts.ForEach(MayFail);
        platforms.Configure = MayFail;

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, freshHost, Token);

        Assert.Multiple(
            () => result.Status.ShouldBe(status),
            () => result.KillingTestId.ShouldBe(status == MutantStatus.Killed ? "a" : null),
            () => failed.ShouldBe(2));
    }

    [Theory]
    [InlineData("crashes,fails", "fails", false)]
    [InlineData("fails,crashes", "fails", false)]
    [InlineData("passes,crashes,crashes too,fails", "fails", true)]
    [InlineData("crashes,crashes too", null, true)]
    [InlineData("crashes,passes", null, false)]
    // It fails alone without the mutant too, so it proves nothing.
    [InlineData("crashes,needs others", null, false)]
    [InlineData("crashes,needs others,fails", "fails", false)]
    public async Task A_test_that_fails_kills_the_mutant_whether_or_not_another_one_ends_the_process_first(string order, string? killer, bool freshHost)
    {
        var platforms = new FakePlatforms(
            new FakeTest("passes", new() { [1] = 1 }, host => { host.State.Add("ready"); return TestOutcome.Passed; }),
            new FakeTest("crashes", new() { [1] = 1 }, Crash),
            new FakeTest("crashes too", new() { [1] = 1 }, Crash),
            new FakeTest("fails", new() { [1] = 1 }, host => host.ActiveMutant == 1 ? TestOutcome.Failed : TestOutcome.Passed),
            new FakeTest("needs others", new() { [1] = 1 }, host => host.State.Contains("ready") ? TestOutcome.Passed : TestOutcome.Failed));
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 1), platforms);
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult result = await runner.RunMutantAsync(1, order.Split(','), s_long, freshHost, Token);

        Assert.Multiple(
            () => (result.Status, result.KillingTestId).ShouldBe((killer is null ? MutantStatus.RuntimeError : MutantStatus.Killed, killer)),
            () => platforms.Hosts.Count(h => !h.Disposed).ShouldBeLessThanOrEqualTo(1));

        static TestOutcome? Crash(FakeHost host) => host.ActiveMutant == 1 ? throw new HostFailedException("gone") : TestOutcome.Passed;
    }

    [Fact]
    public async Task A_second_process_does_not_count_as_a_stage()
    {
        var platforms = new FakePlatforms(InOrder(killedByFirst: 2));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        // One stage, in the order in which "first" fails: the project's own order follows.
        TestStage[] stages = [new(["second", "first"], s_long)];

        StagedRunResult found = await runner.RunMutantInStagesAsync(1, stages, hitLimit: 0, Token);
        StagedRunResult next = await runner.RunMutantInStagesAsync(1, stages, hitLimit: 0, Token);

        Assert.Multiple(
            () => (found.Result.Status, found.StagesRun).ShouldBe((MutantStatus.Survived, 1)),
            () => (next.Result.Status, next.StagesRun).ShouldBe((MutantStatus.Survived, 1)),
            () => RunsWith(platforms, platforms.Hosts.Count - 1).ShouldBe(["1:first,second"]));
    }

    [Fact]
    public async Task A_killing_test_is_checked_again_only_after_tests_that_are_new_to_it()
    {
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1), new FakeTest("b", new() { [2] = 1 }, host => host.ActiveMutant == 2 ? TestOutcome.Failed : TestOutcome.Passed));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        int before = platforms.Hosts.Count;
        TestStage[] stages = [new(["b"], s_long), new(["a"], s_long)];

        MutantStatus[] verdicts =
        [
            (await runner.RunMutantInStagesAsync(1, stages, hitLimit: 0, Token)).Result.Status,
            (await runner.RunMutantInStagesAsync(1, stages, hitLimit: 0, Token)).Result.Status,
            (await runner.RunMutantInStagesAsync(2, stages, hitLimit: 0, Token)).Result.Status,
            (await runner.RunMutantInStagesAsync(3, stages, hitLimit: 0, Token)).Result.Status,
        ];

        Assert.Multiple(
            () => verdicts.ShouldBe([MutantStatus.Killed, MutantStatus.Killed, MutantStatus.Killed, MutantStatus.Survived]),
            // Before the first check, every test runs once without a mutant, the fastest first.
            () => RunsWith(platforms, before).ShouldBe(["1:b 1:a", "0:a,b", "0:b 0:a", "1:b 1:a", "2:b", "0:b", "3:b 3:a"]));

        await runner.RunMutantInStagesAsync(2, [new(["a"], s_long), new(["b"], s_long)], hitLimit: 0, Token);
        RunsWith(platforms, before + 7).ShouldBe(["2:a 2:b", "0:a 0:b"]);
    }

    [Theory]
    [InlineData(1, MutantStatus.Survived, null)]
    [InlineData(2, MutantStatus.Killed, "last")]
    public async Task A_test_that_needs_one_before_it_is_judged_with_every_test(int mutant, MutantStatus status, string? killer)
    {
        var platforms = new FakePlatforms(
            new FakeTest("sets up", Runs: host => { host.State.Add("ready"); return TestOutcome.Passed; }),
            new FakeTest("last", new() { [1] = 1, [2] = 1 }, host => !host.State.Contains("ready") || host.ActiveMutant == 2 ? TestOutcome.Failed : TestOutcome.Passed));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult result = await runner.RunMutantAsync(mutant, ["last"], s_long, freshHost: true, Token);

        (result.Status, result.KillingTestId).ShouldBe((status, killer));
    }

    [Theory]
    [InlineData(1, MutantStatus.Survived, null)]
    [InlineData(2, MutantStatus.Killed, "good")]
    public async Task A_test_that_fails_in_every_order_is_left_out(int mutant, MutantStatus status, string? killer)
    {
        bool broken = false;
        var platforms = new FakePlatforms(
            new FakeTest("bad", new() { [1] = 1, [2] = 1 }, _ => broken ? TestOutcome.Failed : TestOutcome.Passed),
            new FakeTest("good", new() { [1] = 1, [2] = 1 }, host => host.ActiveMutant == 2 ? TestOutcome.Failed : TestOutcome.Passed));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        broken = true;

        MutantRunResult both = await runner.RunMutantAsync(mutant, ["bad", "good"], s_long, freshHost: true, Token);
        MutantRunResult bad = await runner.RunMutantAsync(mutant, ["bad"], s_long, freshHost: true, Token);

        Assert.Multiple(
            () => (both.Status, both.KillingTestId).ShouldBe((status, killer)),
            () => bad.Status.ShouldBe(MutantStatus.Survived));
    }

    [Fact]
    public async Task A_kill_stands_when_the_run_without_the_mutant_does_not_finish()
    {
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        platforms.Configure = host => host.BeforeRun = h => h.ActiveMutant == 0 ? throw new HostFailedException("gone") : Task.CompletedTask;

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, freshHost: true, Token);

        (result.Status, result.KillingTestId).ShouldBe((MutantStatus.Killed, "a"));
    }

    [Fact]
    public void The_options_have_defaults()
    {
        var options = new MtpTestRunnerOptions { TestApplicationPath = "a", MutantCount = 1, WorkingDirectory = "w" };

        Assert.Equal(Math.Max(1, Environment.ProcessorCount / 2), options.Concurrency);
        Assert.Equal(TimeSpan.FromMinutes(2), options.CoverageTimeout);
        Assert.Equal(TimeSpan.FromMinutes(10), options.FirstRunTimeout);
        Assert.Equal(0, options.PropertySeed);
        Assert.Empty(options.MutatedAssemblyPaths);
        Assert.Throws<ArgumentNullException>(() => new MtpTestRunner(null!));
    }

    [Fact]
    public async Task Coverage_tells_what_each_test_and_the_host_itself_reached()
    {
        var platforms = new FakePlatforms(
            new FakeTest("b", new() { [2] = 3, [4] = 1 }) { Duration = TimeSpan.FromHours(1) },
            new FakeTest("a", new() { [1] = 2 }) { Duration = TimeSpan.Zero },
            new FakeTest("c"))
        {
            Configure = h => h.BeforeDiscovery = host =>
            {
                host.Hit(5, 9);
                return Task.CompletedTask;
            },
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        Assert.Empty(runner.Tests);
        Assert.Equal(0, runner.HostsStarted);
        Assert.Null(runner.Sandbox);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Equal([5], coverage.StaticMutantIds);
        Assert.Equal([9], coverage.StaticHitCounts!);
        Assert.Equal(["a", "b", "c"], coverage.Tests.Select(t => t.TestId));
        Assert.Equal([[1], [2, 4], []], coverage.Tests.Select(t => t.CoveredMutantIds));
        Assert.Equal([[2], [3, 1], []], coverage.Tests.Select(t => t.HitCounts!));
        Assert.All(coverage.Tests, t => Assert.True(t.Passed && t.Repeatable));
        Assert.All(coverage.Tests, t => Assert.Null(t.Fingerprint));
        Assert.Equal(TimeSpan.FromHours(1), coverage.Tests[1].Duration);
        // A framework that reports no time: the request's.
        Assert.InRange(coverage.Tests[0].Duration, TimeSpan.FromTicks(1), TimeSpan.FromMinutes(1));
        Assert.Empty(coverage.ProcessStateMutantIds);
        Assert.Equal(0, coverage.Discovered);
        Assert.Equal(3, runner.CoverageRequests);
        Assert.Equal(["a", "b", "c"], runner.Tests.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(1, runner.HostsStarted);
        Assert.False(runner.UsesVsTest);
        // Each test that reaches a mutant runs again.
        Assert.Equal(["a", "a", "b", "b", "c"], platforms.Hosts.Single().Runs.Select(r => r.Tests));
        Assert.All(platforms.Hosts.Single().Runs, r => Assert.False(r.Stops));
        Assert.Equal(["mtp Shop.Tests.dll"], platforms.Starts);
        Assert.Equal(1, runner.Sandbox!.Value.LinkedFiles + runner.Sandbox.Value.CopiedFiles);
    }

    [Fact]
    public async Task Tests_that_fail_or_report_nothing_did_not_pass()
    {
        var platforms = new FakePlatforms(
            new FakeTest("a", Runs: _ => TestOutcome.Failed),
            new FakeTest("b", Runs: _ => TestOutcome.Skipped),
            new FakeTest("c", Runs: _ => null),
            new FakeTest("d", Runs: _ => TestOutcome.Cancelled));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Equal([false, true, false, false], coverage.Tests.Select(t => t.Passed));
    }

    [Fact]
    public async Task A_failed_discovery_costs_the_host_and_not_the_place()
    {
        int discoveries = 0;
        var platforms = new FakePlatforms(new FakeTest("a"))
        {
            Configure = h => h.BeforeDiscovery = _ => ++discoveries == 1 ? throw new HostFailedException("no") : Task.CompletedTask,
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        await Assert.ThrowsAsync<HostFailedException>(() => runner.RunCoveragePassAsync(Token));
        Assert.True(platforms.Hosts[0].Disposed);
        Assert.False(platforms.Hosts[0].Killed);
        CoverageResult coverage = await runner.RunCoveragePassAsync(Token).WaitAsync(TimeSpan.FromMinutes(1), Token);

        Assert.Single(coverage.Tests);
        Assert.Equal(2, runner.HostsStarted);
    }

    [Fact]
    public async Task The_filter_and_what_is_left_out_choose_the_tests()
    {
        var progress = new List<CoverageProgress>();
        var platforms = new FakePlatforms(new FakeTest("a1"), new FakeTest("a2"), new FakeTest("a3"), new FakeTest("b"));
        await using MtpTestRunner runner = NewRunner(Options(filter: "Name~a", leaveOut: t => t.Id == "a2", progress: progress), platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Equal(["a1", "a3"], coverage.Tests.Select(t => t.TestId));
        Assert.Equal(4, coverage.Discovered);
        Assert.Equal(4, runner.Tests.Count);
        Assert.Equal([new("Shop.Tests", 0, 2, 4), new("Shop.Tests", 1, 2, 4), new("Shop.Tests", 2, 2, 4)], progress);
    }

    [Fact]
    public async Task Nothing_runs_when_no_test_is_selected()
    {
        var platforms = new FakePlatforms(new FakeTest("a"))
        {
            Configure = h => h.BeforeDiscovery = host =>
            {
                host.Hit(3, 2);
                return Task.CompletedTask;
            },
        };
        var progress = new List<CoverageProgress>();
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 2, filter: "Name=x", progress: progress), platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Empty(coverage.Tests);
        Assert.Equal([3], coverage.StaticMutantIds);
        Assert.Equal([2], coverage.StaticHitCounts!);
        Assert.Equal(1, coverage.Discovered);
        Assert.Null(coverage.HostCpuUtilization);
        Assert.Empty(progress);
        Assert.Equal(1, runner.HostsStarted);
    }

    [Fact]
    public async Task Tests_run_in_batches_by_name_and_share_the_coverage()
    {
        FakeTest Named(string id, string name, int mutant, TimeSpan duration) =>
            new(id, new() { [mutant] = 2 }) { Discovered = new DiscoveredTest(id, name), Duration = duration };
        var platforms = new FakePlatforms(
            Named("4", "B", 4, TimeSpan.Zero), Named("3", "a", 3, s_long), Named("2", "A", 2, TimeSpan.Zero), Named("1", "A", 1, TimeSpan.Zero));
        await using MtpTestRunner runner = NewRunner(Options(batchSize: 3), platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        // By name, then id, capitals first.
        Assert.Equal(["1", "2", "4", "3"], coverage.Tests.Select(t => t.TestId));
        Assert.Equal(["1,2,4", "1,2,4", "3", "3"], platforms.Hosts.Single().Runs.Select(r => r.Tests));
        Assert.Equal([[1, 2, 4], [1, 2, 4], [1, 2, 4], [3]], coverage.Tests.Select(t => t.CoveredMutantIds));
        // The counts belong to the batch: once.
        Assert.Equal([2, 2, 2], coverage.Tests[0].HitCounts!);
        Assert.Null(coverage.Tests[1].HitCounts);
        Assert.Null(coverage.Tests[2].HitCounts);
        Assert.Equal([2], coverage.Tests[3].HitCounts!);
        Assert.Equal(2, runner.CoverageRequests);
        Assert.Equal(s_long, coverage.Tests[3].Duration);
        Assert.Equal(coverage.Tests[0].Duration, coverage.Tests[1].Duration);
    }

    [Fact]
    public async Task A_batch_shares_the_time_of_its_request_among_tests_that_report_none()
    {
        var timings = new RunTimings();
        var platforms = new FakePlatforms(new FakeTest("a") { Duration = TimeSpan.Zero }, new FakeTest("b", Runs: _ => null), new FakeTest("c") { Duration = TimeSpan.Zero });
        await using MtpTestRunner runner = NewRunner(Options(batchSize: 3, timings: timings), platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        long elapsed = timings["coverage request"]!.Total.Ticks;
        Assert.All(coverage.Tests, t => Assert.Equal(elapsed / 3, t.Duration.Ticks));
        // Nothing left over is not the same as not measured.
        Assert.Equal(elapsed % 3 == 0 ? s_noCost.Ticks : elapsed % 3, coverage.RunOverhead.Ticks);
    }

    [Fact]
    public async Task A_batch_size_below_one_is_one()
    {
        var platforms = new FakePlatforms(new FakeTest("a"), new FakeTest("b"));
        await using MtpTestRunner runner = NewRunner(Options(batchSize: 0), platforms);

        await runner.RunCoveragePassAsync(Token);

        Assert.Equal(2, runner.CoverageRequests);
    }

    [Fact]
    public async Task The_batch_grows_with_every_test_found_not_with_those_selected()
    {
        FakeTest[] tests = [.. Enumerable.Range(0, 257).Select(i => new FakeTest($"t{i:000}"))];
        await using MtpTestRunner runner = NewRunner(Options(filter: "Name~t00"), new FakePlatforms(tests));

        await runner.RunCoveragePassAsync(Token);

        Assert.Equal(5, runner.CoverageRequests);
    }

    [Fact]
    public async Task Each_host_takes_a_fixed_share_of_the_batches()
    {
        var progress = new List<CoverageProgress>();
        // Both hosts are at their first test at the same time.
        using var both = new Barrier(2);
        var platforms = new FakePlatforms([.. "abcde".Select(c => new FakeTest(c.ToString(), Runs: host =>
        {
            if (host.State.Add("started"))
            {
                Assert.True(both.SignalAndWait(TimeSpan.FromSeconds(30)));
            }

            return TestOutcome.Passed;
        }))])
        { Configure = h => h.BeforeRun = _ => Task.Run(() => { }) };
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 2, progress: progress), platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Equal(["a", "b", "c", "d", "e"], coverage.Tests.Select(t => t.TestId));
        Assert.Equal(5, runner.CoverageRequests);
        Assert.Equal(["a,c,e", "b,d"], platforms.Hosts.Select(h => string.Join(',', h.Runs.Select(r => r.Tests))).Order(StringComparer.Ordinal));
        Assert.Equal([0, 1, 2, 3, 4, 5], progress.Select(p => p.Done).Order());
    }

    [Fact]
    public async Task Hosts_start_only_for_the_batches_there_are_when_there_are_fewer()
    {
        var platforms = new FakePlatforms(new FakeTest("a"));
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 3), platforms);

        await runner.RunCoveragePassAsync(Token);

        // All of them are warm for the mutants.
        Assert.Equal(3, runner.HostsStarted);
        Assert.Single(platforms.Hosts.SelectMany(h => h.Runs));
    }

    [Fact]
    public async Task Code_that_runs_less_often_the_second_time_left_state_behind()
    {
        var platforms = new FakePlatforms(
            new FakeTest("a", new() { [1] = 1 }, host =>
            {
                // A cache: filled by the first run only. 3 is reached again, but less often, and 4 more often.
                host.Hit(2, host.State.Contains("a") ? 0 : 1);
                host.Hit(3, host.State.Contains("a") ? 1 : 2);
                host.Hit(4, host.State.Add("a") ? 1 : 2);
                return TestOutcome.Passed;
            }),
            new FakeTest("b", new() { [2] = 1 }));

        await using (MtpTestRunner runner = NewRunner(Options(), platforms))
        {
            CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
            Assert.Equal([2, 3], coverage.ProcessStateMutantIds);
            Assert.Equal([1, 1, 2, 1], coverage.Tests[0].HitCounts!);
            Assert.All(coverage.Tests, t => Assert.True(t.Repeatable));
        }

        await using (MtpTestRunner runner = NewRunner(Options(vary: true), platforms))
        {
            Assert.Equal([2], (await runner.RunCoveragePassAsync(Token)).ProcessStateMutantIds);
        }
    }

    [Fact]
    public async Task A_test_that_fails_the_second_time_is_not_repeatable_and_its_batch_says_nothing_of_state()
    {
        var platforms = new FakePlatforms(
            new FakeTest("a", new() { [1] = 1 }),
            new FakeTest("b", null, host =>
            {
                bool first = host.State.Add("b");
                host.Hit(2, first ? 1 : 0);
                return first ? TestOutcome.Passed : TestOutcome.Failed;
            }));
        await using MtpTestRunner runner = NewRunner(Options(batchSize: 2), platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Equal([true, false], coverage.Tests.Select(t => t.Repeatable));
        Assert.All(coverage.Tests, t => Assert.True(t.Passed));
        Assert.Empty(coverage.ProcessStateMutantIds);
    }

    [Theory]
    [InlineData(1, "Without a mutant, this test did not end within 1 s: a. Make it end, or leave it out with --test-filter.")]
    [InlineData(5, "Without a mutant, one of these tests did not end within 1 s: a, b, c and 2 more. Make it end, or leave it out with --test-filter.")]
    public async Task Tests_that_do_not_end_the_first_time_are_named(int tests, string expected)
    {
        var platforms = new FakePlatforms([.. "abcde".Take(tests).Select(t => new FakeTest(t.ToString()))])
        {
            Configure = h => h.BeforeRun = _ => Task.Delay(Timeout.Infinite, Token),
        };
        // The batch of five gets 40 s more than one test.
        await using MtpTestRunner runner = NewRunner(Options(batchSize: 5, firstRunTimeout: TimeSpan.FromMilliseconds(600) - (TimeSpan.FromSeconds(10) * (tests - 1))), platforms);

        HostFailedException error = await Should.ThrowAsync<HostFailedException>(() => runner.RunCoveragePassAsync(Token));

        Assert.Multiple(
            () => error.Message.ShouldBe(expected),
            () => error.InnerException.ShouldBeOfType<HostTimeoutException>());
    }

    [Fact]
    public async Task A_slow_test_has_time_to_run_again_without_a_mutant()
    {
        // It said that it takes 10 s, more than the usual limit, and the check of its kill takes longer than that limit too.
        var platforms = new FakePlatforms(FakeTest.Kills("slow", 1) with { Duration = TimeSpan.FromSeconds(10) })
        {
            Configure = h => h.BeforeRun = host => host.Runs.Count > 2 && host.ActiveMutant == 0 ? Task.Delay(700, Token) : Task.CompletedTask,
        };
        await using MtpTestRunner runner = NewRunner(Options(coverageTimeout: TimeSpan.FromMilliseconds(300)), platforms);
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult result = await runner.RunMutantAsync(1, ["slow"], s_long, Token);
        IReadOnlyCollection<int> doubtful = await runner.FindDoubtfulVerdictsAsync(Token);

        Assert.Multiple(
            () => result.Status.ShouldBe(MutantStatus.Killed),
            () => doubtful.ShouldBeEmpty(),
            () => platforms.Hosts.ShouldHaveSingleItem().Runs.Select(r => r.Mutant).ShouldContain(0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_batch_that_hangs_or_crashes_the_second_time_is_not_repeatable_and_costs_the_host(bool hangs)
    {
        var platforms = new FakePlatforms(new FakeTest("a", new() { [1] = 1 }), new FakeTest("b", new() { [2] = 1 }))
        {
            Configure = h => h.BeforeRun = host =>
                host.Runs.Count == 2 && host.ProcessId == 101 ? hangs ? Task.Delay(Timeout.Infinite, Token) : throw new HostFailedException("gone") : Task.CompletedTask,
        };
        await using MtpTestRunner runner = NewRunner(Options(coverageTimeout: hangs ? TimeSpan.FromMilliseconds(500) : s_long), platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Equal([false, true], coverage.Tests.Select(t => t.Repeatable));
        Assert.Equal([[1], [2]], coverage.Tests.Select(t => t.CoveredMutantIds));
        Assert.Equal(["a,a", "b,b"], platforms.Hosts.Select(h => string.Join(',', h.Runs.Select(r => r.Tests))));
        Assert.True(platforms.Hosts[0].Disposed);
        Assert.False(platforms.Hosts[1].Disposed);
        Assert.Empty(coverage.ProcessStateMutantIds);
    }

    [Fact]
    public async Task A_coverage_run_that_fails_ends_the_pass_and_the_host()
    {
        var platforms = new FakePlatforms(new FakeTest("a")) { Configure = h => h.BeforeRun = _ => throw new HostFailedException("gone") };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        await Assert.ThrowsAsync<HostFailedException>(() => runner.RunCoveragePassAsync(Token));

        Assert.True(platforms.Hosts.Single().Disposed);
    }

    [Theory]
    [InlineData(1, 120)]
    [InlineData(2, 130)]
    [InlineData(5, 160)]
    public void Each_further_test_of_a_batch_adds_time(int tests, int seconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(seconds), MtpTestRunner.BatchTimeout(TimeSpan.FromMinutes(2), tests));
    }

    /// <summary>What a request costs that shows no cost of its own.</summary>
    private static readonly TimeSpan s_noCost = TimeSpan.FromMilliseconds(1);

    [Fact]
    public async Task The_overhead_of_a_request_is_the_middle_one_and_at_least_a_millisecond_when_none_shows()
    {
        FakeTest Long(string id) => new(id) { Duration = TimeSpan.FromHours(1) };
        FakeTest Short(string id) => new(id) { Duration = TimeSpan.FromTicks(1) };

        Assert.Equal(s_noCost, await OverheadAsync(Long("a"), Long("b"), Short("c")));
        Assert.NotEqual(s_noCost, await OverheadAsync(Long("a"), Short("b"), Short("c")));
        // Of an even number the higher of the two in the middle.
        Assert.NotEqual(s_noCost, await OverheadAsync(Long("a"), Long("b"), Short("c"), Short("d")));
        Assert.Equal(s_noCost, await OverheadAsync(Long("a")));

        async Task<TimeSpan> OverheadAsync(params FakeTest[] tests)
        {
            await using MtpTestRunner runner = NewRunner(Options(), new FakePlatforms(tests));
            return (await runner.RunCoveragePassAsync(Token)).RunOverhead;
        }
    }

    [Fact]
    public async Task A_run_that_takes_too_long_is_watched_for_an_endless_loop()
    {
        int[]? limits = null;
        var platforms = new FakePlatforms(new FakeTest("a", new() { [1] = 200, [2] = 1 }) { Duration = TimeSpan.FromMilliseconds(1) })
        {
            Configure = h => h.BeforeRun = async host =>
            {
                // Mutant 1 goes round in a loop that holds mutant 2, until the counters are watched.
                while (host.ActiveMutant == 1 && limits is null)
                {
                    await Task.Delay(5, Token);
                    if (host.Captures)
                    {
                        limits = host.Page.ReadHitCounts();
                        host.ReachHitLimit(HitLimitCause.Watch);
                    }
                }
            },
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, hitLimit: 1000, Token);

        Assert.Equal((MutantStatus.HitLimit, MutantRunResult.EndlessLoopReason), (result.Status, result.Reason));
        Assert.Equal([-10_000, -20_000, -10_000, -10_000, -10_000, -10_000], limits!);
        // The host goes on, without the watch.
        Assert.False(platforms.Hosts.Single().Captures);
        Assert.Equal(MutantStatus.Survived, (await runner.RunMutantAsync(2, ["a"], s_long, freshHost: false, hitLimit: 1000, Token)).Status);
        Assert.Equal(1, runner.HostsStarted);
    }

    [Fact]
    public async Task A_test_stuck_in_a_loop_beside_the_failed_one_is_stopped_and_the_mutant_is_killed()
    {
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1))
        {
            Configure = h => h.StopsAfter = async host =>
            {
                while (!host.Captures)
                {
                    await Task.Delay(5, Token);
                }

                host.ReachHitLimit(HitLimitCause.Watch);
            },
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, hitLimit: 1000, Token).WaitAsync(s_long, Token);

        Assert.Equal((MutantStatus.Killed, "a"), (result.Status, result.KillingTestId));
        Assert.False(platforms.Hosts.Single().Captures);
    }

    [Fact]
    public async Task Without_a_hit_limit_or_a_coverage_pass_nothing_is_watched()
    {
        bool watched = false;
        var platforms = new FakePlatforms(new FakeTest("a") { Duration = TimeSpan.FromMilliseconds(1) })
        {
            Configure = h => h.BeforeRun = async host =>
            {
                if (host.ActiveMutant != 0)
                {
                    await Task.Delay(400, Token);
                    watched |= host.Captures;
                }
            },
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        await runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, hitLimit: 1000, Token);
        await runner.RunCoveragePassAsync(Token);
        await runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, hitLimit: 0, Token);

        Assert.False(watched);
    }

    [Fact]
    public async Task Endless_recursion_is_named_as_the_reason()
    {
        var platforms = new FakePlatforms(new FakeTest("a", Runs: host =>
        {
            host.ReachHitLimit(HitLimitCause.Stack);
            return TestOutcome.Failed;
        }));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, hitLimit: 10, Token);

        Assert.Equal((MutantStatus.HitLimit, MutantRunResult.EndlessRecursionReason), (result.Status, result.Reason));
        Assert.True(MutantRunResult.IsHitLimitReason(result.Reason));
        Assert.True(MutantRunResult.IsHitLimitReason(MutantRunResult.EndlessLoopReason));
    }

    [Fact]
    public async Task A_test_that_is_not_found_in_its_class_is_looked_for_everywhere()
    {
        StandIns.Compile(Path.Combine(_output.Output, "xunit.v3.core.dll"), """
            namespace Xunit.v3
            {
                public class XunitTestFrameworkDiscoverer
                {
                    public System.Reflection.Assembly TestAssembly;
                    protected virtual System.Type[] GetExportedTypes() => TestAssembly.GetExportedTypes();
                }
            }
            """);
        string[] ids = ["a", "b"];
        var platforms = new FakePlatforms([.. ids.Select(id => new FakeTest(
            id,
            new() { [1] = 1 },
            // Test b is not in the class it names.
            Runs: h => id == "b" && h.Classes!.ClassesOf([id]).Length > 0 ? null : TestOutcome.Passed) { Discovered = new DiscoveredTest(id, id, ClassName: "Shop.Tests") })]);
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.All(coverage.Tests, t => Assert.True(t.Passed));
        // What the test that was not found reached does not count twice.
        Assert.All(coverage.Tests, t => Assert.Equal([1], t.HitCounts!));
        FakeHost host = platforms.Hosts.Single();
        Assert.Equal("Shop.Tests", host.Classes!.ClassesOf(["a"]));
        Assert.Equal("", host.Classes!.ClassesOf(["b"]));
        Assert.Equal(["a", "a", "b", "b", "b"], host.Runs.Select(r => r.Tests));
    }

    [Fact]
    public async Task The_cpu_time_of_the_hosts_and_every_step_is_measured()
    {
        var timings = new RunTimings();
        TimeSpan used = TimeSpan.Zero;
        var platforms = new FakePlatforms(new FakeTest("a"), new FakeTest("b"))
        {
            Cpu = id =>
            {
                Assert.Equal(101, id);
                return used += TimeSpan.FromMilliseconds(250 * Environment.ProcessorCount);
            },
        };

        await using (MtpTestRunner runner = NewRunner(Options(timings: timings), platforms))
        {
            CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
            Assert.Equal(0.25, coverage.HostCpuUtilization);
            await runner.RunMutantAsync(1, ["a"], s_long, freshHost: true, Token);
        }

        Assert.Equal(["sandbox copy", "guards", "host start", "discovery", "coverage request", "host start (fresh)", "host stop"], timings.Entries.Select(e => e.Name));
        Assert.Equal([1, 1, 1, 1, 2, 1, 1], timings.Entries.Select(e => e.Count));
        Assert.All(timings.Entries, e => Assert.True(e.Total > TimeSpan.Zero));
        Assert.Equal($"hosts used 25% of the machine's {Environment.ProcessorCount} cores", timings["coverage request"]!.Note);
        Assert.Equal("1 files linked (0.0 MB), 0 copied (0.0 MB)", timings["sandbox copy"]!.Note);
    }

    [Fact]
    public async Task Too_few_requests_measure_no_cpu_time()
    {
        var timings = new RunTimings();
        await using MtpTestRunner runner = NewRunner(Options(timings: timings), new FakePlatforms(new FakeTest("a")));

        Assert.Null((await runner.RunCoveragePassAsync(Token)).HostCpuUtilization);
        Assert.Null(timings["coverage request"]!.Note);
    }

    [Fact]
    public async Task A_mutant_is_active_with_its_limit_while_its_tests_run()
    {
        int limit = 0;
        var platforms = new FakePlatforms(new FakeTest("a", Runs: h =>
        {
            limit = h.HitLimit;
            return TestOutcome.Passed;
        }));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        MutantRunResult result = await runner.RunMutantAsync(3, ["a"], s_long, freshHost: false, hitLimit: 77, Token);

        FakeHost host = platforms.Hosts.Single();
        Assert.Equal((MutantStatus.Survived, null, null), (result.Status, result.KillingTestId, result.Reason));
        Assert.True(result.Duration > TimeSpan.Zero);
        Assert.Equal([(3, "a", true)], host.Runs);
        Assert.Equal(77, limit);
        Assert.Equal(0, host.ActiveMutant);
        Assert.Equal([(3, null)], host.Unchecked);

        await runner.RunMutantAsync(2, ["a"], s_long, Token);
        Assert.Equal(0, limit);
        await runner.RunMutantAsync(2, ["a"], s_long, freshHost: true, Token);
        Assert.Equal(0, limit);
        int started = runner.HostsStarted;
        await Assert.ThrowsAsync<ArgumentNullException>(() => runner.RunMutantAsync(1, null!, s_long, freshHost: true, Token));
        Assert.Equal(started, runner.HostsStarted);
    }

    /// <summary>Fails with the mutant 3, but only when threads pause there; with the original code as <paramref name="original"/> says.</summary>
    private static FakeTest Racing(TestOutcome original) => new("a", Runs: h => h.Pauses switch
    {
        Pauses.AtMutant when h.ActiveMutant == 3 => TestOutcome.Failed,
        Pauses.AtOriginal => original,
        _ => TestOutcome.Passed,
    });

    [Fact]
    public async Task With_pauses_every_run_has_a_process_of_its_own()
    {
        var platforms = new FakePlatforms(Racing(TestOutcome.Passed));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        MutantRunResult[] results = [];

        await Should.NotThrowAsync(async () => results =
        [
            await runner.RunMutantAsync(3, ["a"], s_long, freshHost: false, hitLimit: 77, Token),
            await runner.RunWithPausesAsync(3, ["a"], s_long, hitLimit: 77, original: false, Token),
            await runner.RunWithPausesAsync(3, ["a"], s_long, hitLimit: 0, original: true, Token),
            await runner.RunMutantAsync(3, ["a"], s_long, freshHost: false, hitLimit: 77, Token),
        ]);

        Assert.Multiple(
            () => runner.CanPause.ShouldBeTrue(),
            () => results.Select(r => (r.Status, r.KillingTestId)).ShouldBe([(MutantStatus.Survived, null), (MutantStatus.Killed, "a"), (MutantStatus.Survived, null), (MutantStatus.Survived, null)]),
            () => platforms.Hosts.Select(h => h.Runs.Count).ShouldBe([2, 1, 1]),
            () => platforms.Hosts.Select(h => h.MutantAtStart).ShouldBe([0, 3, 3]));
    }

    [Fact]
    public async Task With_pauses_the_original_code_can_fail_a_test_too()
    {
        await using MtpTestRunner runner = NewRunner(Options(), new FakePlatforms(Racing(TestOutcome.Failed)));

        (await runner.RunWithPausesAsync(3, ["a"], s_long, hitLimit: 0, original: true, Token)).Status.ShouldBe(MutantStatus.Killed);
        await Should.ThrowAsync<ArgumentNullException>(() => runner.RunWithPausesAsync(3, null!, s_long, hitLimit: 0, original: false, Token));
    }

    [Fact]
    public async Task The_first_failure_by_name_kills_whichever_came_first()
    {
        FakeTest Failing(string id, string name) => new(id, Runs: h => h.ActiveMutant == 0 ? TestOutcome.Passed : TestOutcome.Failed) { Discovered = new DiscoveredTest(id, name) };
        var platforms = new FakePlatforms(Failing("1", "c"), Failing("4", "b"), Failing("3", "b"), new FakeTest("0") { Discovered = new DiscoveredTest("0", "a") });
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult result = await runner.RunMutantAsync(1, ["1", "4", "3", "0"], s_long, Token);

        Assert.Equal((MutantStatus.Killed, "3"), (result.Status, result.KillingTestId));
        Assert.True(result.Duration > TimeSpan.Zero);
        Assert.Equal([(1, "3")], platforms.Hosts.Single().Unchecked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_run_without_results_is_an_error(bool fresh)
    {
        var platforms = new FakePlatforms(new FakeTest("a", Runs: _ => null));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, fresh, Token);

        Assert.Equal(MutantStatus.RuntimeError, result.Status);
        Assert.True(result.Duration > TimeSpan.Zero);
        Assert.Empty(platforms.Hosts[0].Unchecked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Past_the_hit_limit_is_no_kill(bool fresh)
    {
        var platforms = new FakePlatforms(new FakeTest("a", Runs: host =>
        {
            host.ReachHitLimit();
            return TestOutcome.Failed;
        }));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, fresh, hitLimit: 10, Token);

        Assert.Equal((MutantStatus.HitLimit, null, MutantRunResult.HitLimitReason(10)), (result.Status, result.KillingTestId, result.Reason));
        Assert.True(result.Duration > TimeSpan.Zero);
        Assert.Equal(fresh, platforms.Hosts.Single().Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_host_that_crashes_is_replaced(bool limitReached)
    {
        var platforms = new FakePlatforms(new FakeTest("a"))
        {
            Configure = h => h.BeforeRun = host =>
            {
                if (host.ProcessId != 101)
                {
                    return Task.CompletedTask;
                }

                if (limitReached)
                {
                    host.ReachHitLimit();
                }

                throw new HostFailedException("gone");
            },
        };
        var timings = new RunTimings();
        await using MtpTestRunner runner = NewRunner(Options(timings: timings), platforms);

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, hitLimit: 10, Token);
        Assert.Equal(limitReached ? 1 : 2, timings["host stop"]!.Count);
        MutantRunResult next = await runner.RunMutantAsync(1, ["a"], s_long, Token);

        // Without a limit that says why, the crash proves nothing, and the mutant gets another process.
        Assert.Equal((limitReached ? MutantStatus.HitLimit : MutantStatus.Survived, limitReached ? MutantRunResult.HitLimitReason(10) : null), (result.Status, result.Reason));
        Assert.Equal(MutantStatus.Survived, next.Status);
        Assert.True(platforms.Hosts[0].Disposed);
        Assert.Equal(limitReached ? 2 : 3, runner.HostsStarted);
    }

    [Theory]
    [InlineData(10, MutantStatus.HitLimit, 2)]
    [InlineData(0, MutantStatus.RuntimeError, 3)] // without hit limits nothing looks for endless recursion
    public async Task A_process_that_ends_because_its_stack_was_full_is_endless_recursion(int hitLimit, MutantStatus status, int hosts)
    {
        var platforms = new FakePlatforms(new FakeTest("a"))
        {
            Configure = h =>
            {
                h.FullStack = true;
                h.BeforeRun = host => host.ActiveMutant == 1 ? throw new HostFailedException("gone") : Task.CompletedTask;
            },
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunMutantAsync(2, ["a"], s_long, Token);

        // Another mutant ran in the first process, so the crash there proves nothing.
        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, hitLimit, Token);

        Assert.Multiple(
            () => result.Status.ShouldBe(status),
            () => result.Reason.ShouldBe(hitLimit > 0 ? MutantRunResult.EndlessRecursionReason : null),
            () => runner.HostsStarted.ShouldBe(hosts));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)] // what the mutant before it left counts too, so it gets a process of its own
    public async Task A_mutant_that_fills_the_memory_is_stopped(bool usedBefore, int hosts)
    {
        var platforms = new FakePlatforms(new FakeTest("a"))
        {
            Configure = h => h.BeforeRun = host =>
            {
                if (host.ActiveMutant != 1)
                {
                    return Task.CompletedTask;
                }

                host.Bytes = 1L << 60;
                return Task.Delay(Timeout.Infinite, Token);
            },
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);
        if (usedBefore)
        {
            await runner.RunMutantAsync(2, ["a"], s_long, Token);
        }

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, hitLimit: 10, Token);

        Assert.Multiple(
            () => (result.Status, result.Reason).ShouldBe((MutantStatus.HitLimit, MutantRunResult.MemoryLimitReason)),
            () => result.Duration.ShouldBeLessThan(s_long),
            () => platforms.Hosts.Where(h => h.Runs.Any(r => r.Mutant == 1)).Select(h => h.Killed).ShouldBe(Enumerable.Repeat(true, hosts)));
    }

    [Fact]
    public async Task Tests_that_need_much_memory_themselves_do_not_stop_a_mutant()
    {
        var platforms = new FakePlatforms(new FakeTest("a"))
        {
            Configure = h => h.BeforeRun = async host =>
            {
                host.Bytes = 1L << 50;
                await Task.Delay(host.ActiveMutant == 1 ? TimeSpan.FromSeconds(1) : TimeSpan.Zero, Token);
            },
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunCoveragePassAsync(Token);

        (await runner.RunMutantAsync(1, ["a"], s_long, freshHost: true, hitLimit: 10, Token)).Status.ShouldBe(MutantStatus.Survived);
    }

    [Fact]
    public async Task A_timeout_costs_a_warm_host()
    {
        var platforms = new FakePlatforms(new FakeTest("a")) { Configure = h => h.BeforeRun = host => host.ProcessId == 101 ? Task.Delay(Timeout.Infinite, Token) : Task.CompletedTask };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], TimeSpan.FromMilliseconds(20), Token);

        Assert.Equal(new MutantRunResult(MutantStatus.Timeout, null, TimeSpan.FromMilliseconds(20)), result);
        Assert.Equal(MutantStatus.Survived, (await runner.RunMutantAsync(1, ["a"], s_long, Token)).Status);
        Assert.Equal(2, runner.HostsStarted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_happens_to_a_fresh_host_does_not_touch_the_warm_one(bool crashes)
    {
        var platforms = new FakePlatforms(new FakeTest("a"))
        {
            Configure = h => h.BeforeRun = host => host.ProcessId == 101 ? Task.CompletedTask : crashes ? throw new HostFailedException("gone") : Task.Delay(Timeout.Infinite, Token),
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunMutantAsync(1, ["a"], s_long, Token);

        MutantRunResult result = await runner.RunMutantAsync(4, ["a"], TimeSpan.FromMilliseconds(20), freshHost: true, hitLimit: 9, Token);

        Assert.Equal(crashes ? MutantStatus.RuntimeError : MutantStatus.Timeout, result.Status);
        Assert.Equal(0, platforms.Hosts[0].MutantAtStart);
        // Active before the process starts, so static initialization sees it.
        Assert.Equal(4, platforms.Hosts[1].MutantAtStart);
        Assert.False(platforms.Hosts[0].Disposed);
        Assert.True(platforms.Hosts[1].Disposed);
        await runner.RunMutantAsync(1, ["a"], s_long, Token);
        Assert.Equal(crashes ? 3 : 2, runner.HostsStarted);
    }

    [Fact]
    public async Task A_fresh_host_gives_a_verdict_and_ends()
    {
        var limits = new List<int>();
        var platforms = new FakePlatforms(FakeTest.Kills("a", 2)) { Configure = h => limits.Add(h.HitLimit) };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        MutantRunResult killed = await runner.RunMutantAsync(2, ["a"], s_long, freshHost: true, hitLimit: 9, Token);
        MutantRunResult survived = await runner.RunMutantAsync(1, ["a"], s_long, freshHost: true, Token);

        Assert.Equal((MutantStatus.Killed, "a"), (killed.Status, killed.KillingTestId));
        Assert.Equal(MutantStatus.Survived, survived.Status);
        // No warm host starts only to hold their place; the second one checks the kill without the mutant.
        Assert.Equal([9, 0, 0], limits);
        Assert.Equal([true, true, true], platforms.Hosts.Select(h => h.Disposed));
        Assert.All(platforms.Hosts, h => Assert.Empty(h.Unchecked));
    }

    [Fact]
    public async Task Stages_share_one_fresh_host_and_end_with_the_first_failure()
    {
        var platforms = new FakePlatforms(new FakeTest("a"), FakeTest.Kills("b", 2), new FakeTest("c"));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        TestStage[] stages = [new(["a"], s_long), new(["b"], s_long * 2), new(["c"], s_long * 3)];

        StagedRunResult killed = await runner.RunMutantInStagesAsync(2, stages, hitLimit: 9, Token);
        StagedRunResult survived = await runner.RunMutantInStagesAsync(1, stages, hitLimit: 9, Token);

        Assert.Multiple(
            () => (killed.Result.Status, killed.Result.KillingTestId, killed.StagesRun, killed.Limit).ShouldBe((MutantStatus.Killed, "b", 2, s_long * 2)),
            () => (survived.Result.Status, survived.StagesRun, survived.Limit).ShouldBe((MutantStatus.Survived, 3, s_long * 3)),
            () => killed.Result.Duration.ShouldBeGreaterThan(TimeSpan.Zero),
            () => platforms.Hosts.Count.ShouldBe(3),
            // Active from the start of the process to the last stage.
            () => platforms.Hosts[0].Runs.ShouldBe([(2, "a", true), (2, "b", true)]),
            // The same stages without the mutant, to check the kill.
            () => platforms.Hosts[1].Runs.ShouldBe([(0, "a", false), (0, "b", false)]),
            () => platforms.Hosts[2].Runs.ShouldBe([(1, "a", true), (1, "b", true), (1, "c", true)]),
            () => platforms.Hosts.ShouldAllBe(h => h.Disposed),
            () => platforms.Hosts.Select(h => h.MutantAtStart).ShouldBe([2, 0, 1]));
        (await Should.ThrowAsync<ArgumentNullException>(() => runner.RunMutantInStagesAsync(1, null!, 0, Token))).ParamName.ShouldBe("stages");
    }

    [Theory]
    [InlineData("limit", MutantStatus.HitLimit)]
    [InlineData("crash", MutantStatus.RuntimeError)]
    [InlineData("hang", MutantStatus.Timeout)]
    [InlineData("nothing", MutantStatus.RuntimeError)]
    public async Task A_stage_that_ends_badly_is_the_last(string how, MutantStatus expected)
    {
        var platforms = new FakePlatforms(new FakeTest("a"), new FakeTest("b", Runs: h =>
        {
            if (how == "limit")
            {
                h.ReachHitLimit();
            }

            return how == "nothing" ? null : TestOutcome.Passed;
        }), new FakeTest("c"))
        {
            Configure = h => h.BeforeRun = host => host.Runs[^1].Tests != "b" ? Task.CompletedTask
                : how == "crash" ? throw new HostFailedException("gone")
                : how == "hang" ? Task.Delay(Timeout.Infinite, Token)
                : Task.CompletedTask,
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        TimeSpan limit = how == "hang" ? TimeSpan.FromMilliseconds(200) : s_long;

        StagedRunResult result = await runner.RunMutantInStagesAsync(1, [new(["a"], s_long), new(["b"], limit), new(["c"], s_long)], hitLimit: 9, Token);

        (result.Result.Status, result.StagesRun, result.Limit).ShouldBe((expected, 2, limit));
        // After a second crash the tests that did not end the process get their turn.
        platforms.Hosts.Select(h => string.Join(',', h.Runs.Select(r => r.Tests))).ShouldBe(expected == MutantStatus.RuntimeError ? ["a,b", "a,b", "a,b", "c"] : ["a,b"]);
    }

    [Theory]
    [InlineData(0.6, true, true)]
    [InlineData(0.5, true, false)]
    [InlineData(0.6, false, false)]
    public async Task Hosts_that_keep_the_cores_busy_start_again_with_fewer_threads(double busy, bool xunit, bool limited)
    {
        StandIns.Compile(_output.Application, "public class Tests { }");
        if (xunit)
        {
            StandIns.Compile(Path.Combine(_output.Output, "xunit.v3.core.dll"), """
                namespace Xunit.v3 { public class XunitTestFrameworkDiscoverer { System.Reflection.Assembly _a; protected virtual System.Type[] GetExportedTypes() => _a.GetExportedTypes(); } }
                """);
        }

        // As many hosts as cores, each busy for its share of the time.
        int hosts = Math.Max(2, Environment.ProcessorCount);
        var used = new System.Collections.Concurrent.ConcurrentDictionary<int, bool>();
        FakeTest[] tests = [.. Enumerable.Range(0, 2 * hosts).Select(i => new FakeTest($"t{i:D3}"))];
        var platforms = new FakePlatforms(tests)
        {
            Cpu = id => used.TryAdd(id, true) ? TimeSpan.Zero : TimeSpan.FromSeconds(busy * Environment.ProcessorCount / hosts),
        };
        await using var runner = new MtpTestRunner(Options(concurrency: hosts), platforms, new OneSecond());

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        await runner.RunMutantAsync(1, ["t000"], s_long, Token);

        string settings = Path.Combine(_output.Work, "sandbox", "xunit.runner.json");
        Assert.Multiple(
            () => coverage.HostCpuUtilization!.Value.ShouldBe(busy, 0.001),
            () => File.Exists(settings).ShouldBe(limited),
            () => platforms.Hosts.Count(h => h.Disposed).ShouldBe(limited ? hosts : 0),
            () => platforms.Hosts.Count.ShouldBe(limited ? hosts + 1 : hosts));
        (await runner.FindDoubtfulVerdictsAsync(Token)).ShouldBeEmpty();
    }

    /// <summary>A clock on which everything takes a second.</summary>
    private sealed class OneSecond : TimeProvider
    {
        private int _reads;

        public override long TimestampFrequency => 1;

        public override long GetTimestamp() => Interlocked.Increment(ref _reads) == 1 ? 1 : 2;
    }

    [Fact]
    public async Task A_fresh_host_that_does_not_start_is_an_error()
    {
        var platforms = new FakePlatforms(new FakeTest("a")) { MtpFails = start => start is 2 or 3 };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunMutantAsync(1, ["a"], s_long, Token);

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, freshHost: true, Token);

        Assert.Equal(new MutantRunResult(MutantStatus.RuntimeError, null, TimeSpan.Zero), result);
        Assert.False(platforms.Hosts.Single().Disposed);
    }

    [Fact]
    public async Task A_host_that_did_not_stop_in_time_is_killed_and_its_verdicts_are_in_doubt()
    {
        var platforms = new FakePlatforms(FakeTest.Kills("a", 2)) { Configure = h => h.Stoppable = h.ProcessId != 101 };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunMutantAsync(1, ["a"], s_long, Token);

        MutantRunResult killed = await runner.RunMutantAsync(2, ["a"], s_long, Token);

        Assert.Equal((MutantStatus.Killed, "a"), (killed.Status, killed.KillingTestId));
        Assert.True(platforms.Hosts[0].Killed);
        Assert.Equal([1], await runner.FindDoubtfulVerdictsAsync(Token));
        Assert.Equal(1, runner.DoubtfulVerdicts);
    }

    [Fact]
    public async Task A_mutant_that_hangs_in_its_slower_tests_is_not_in_doubt()
    {
        var platforms = new FakePlatforms(new FakeTest("fast"), new FakeTest("slow"))
        {
            Configure = h => h.BeforeRun = host => host.ActiveMutant == 2 && host.Runs[^1].Tests == "slow" ? Task.Delay(Timeout.Infinite, Token) : Task.CompletedTask,
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunMutantAsync(1, ["fast"], s_long, Token);
        await runner.RunMutantAsync(2, ["fast"], s_long, Token);

        MutantRunResult hung = await runner.RunMutantAsync(2, ["slow"], TimeSpan.FromMilliseconds(200), Token);

        hung.Status.ShouldBe(MutantStatus.Timeout);
        // The survivor of the host that is gone is, though.
        (await runner.FindDoubtfulVerdictsAsync(Token)).ShouldBe([1]);
    }

    [Fact]
    public async Task Verdicts_of_a_sound_host_stand()
    {
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1), FakeTest.Kills("b", 2));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunMutantAsync(1, ["a", "b"], s_long, Token);
        await runner.RunMutantAsync(2, ["a", "b"], s_long, Token);
        await runner.RunMutantAsync(1, ["a"], s_long, Token);
        await runner.RunMutantAsync(3, ["a"], s_long, Token);

        Assert.Empty(await runner.FindDoubtfulVerdictsAsync(Token));

        FakeHost host = platforms.Hosts.Single();
        // "a" passed with other mutants after it had killed one, which shows as much as a check would.
        Assert.Equal((0, "b", false), host.Runs[^1]);
        Assert.Empty(host.Unchecked);
        Assert.False(host.Disposed);
        // Nothing killed since: nothing to check.
        await runner.RunMutantAsync(3, ["a"], s_long, Token);
        Assert.Empty(await runner.FindDoubtfulVerdictsAsync(Token));
        Assert.Equal((3, "a", true), host.Runs[^1]);
        Assert.Empty(host.Unchecked);
        Assert.Equal(1, runner.HostsStarted);
    }

    public static TheoryData<string> Breaks => ["fails", "reports nothing", "crashes", "hangs"];

    [Theory]
    [MemberData(nameof(Breaks))]
    public async Task Verdicts_of_a_broken_host_are_in_doubt_and_judged_again(string how)
    {
        // Mutant 3 leaves the first host broken: "a" fails there from then on.
        var platforms = new FakePlatforms(new FakeTest("a", Runs: host =>
        {
            if (host.ActiveMutant == 3)
            {
                host.State.Add("broken");
                return TestOutcome.Failed;
            }

            return !host.State.Contains("broken") ? TestOutcome.Passed : how == "reports nothing" && host.ActiveMutant == 0 ? null : TestOutcome.Failed;
        }))
        {
            Configure = h => h.BeforeRun = host =>
                !host.State.Contains("broken") || host.ActiveMutant != 0 ? Task.CompletedTask
                : how == "crashes" ? throw new HostFailedException("gone")
                : how == "hangs" ? Task.Delay(Timeout.Infinite, Token)
                : Task.CompletedTask,
        };
        await using MtpTestRunner runner = NewRunner(Options(coverageTimeout: how == "hangs" ? TimeSpan.FromMilliseconds(500) : s_long), platforms);
        await runner.RunMutantAsync(4, ["a"], s_long, Token);
        await runner.RunMutantAsync(3, ["a"], s_long, Token);
        MutantRunResult wrong = await runner.RunMutantAsync(1, ["a"], s_long, Token);
        Assert.Equal(MutantStatus.Killed, wrong.Status);

        Assert.Equal([1, 3, 4], await runner.FindDoubtfulVerdictsAsync(Token));

        Assert.True(platforms.Hosts[0].Disposed);
        Assert.Equal(3, runner.DoubtfulVerdicts);
        MutantRunResult right = await runner.RunMutantAsync(1, ["a"], s_long, Token);
        Assert.Equal(MutantStatus.Survived, right.Status);
        // Judged in a process of its own, whatever was asked for.
        Assert.Equal(1, platforms.Hosts[^1].MutantAtStart);
    }

    [Fact]
    public async Task Many_kills_are_checked_while_the_run_goes_on()
    {
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1), new FakeTest("b"));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunMutantAsync(2, ["b"], s_long, Token);
        for (int i = 1; i < MtpTestRunner.KillsPerCheck; i++)
        {
            await runner.RunMutantAsync(1, ["a"], s_long, Token);
        }

        FakeHost host = platforms.Hosts.Single();
        Assert.DoesNotContain(host.Runs, r => r.Mutant == 0);
        Assert.Equal(25, host.Unchecked.Count);
        MutantRunResult last = await runner.RunMutantAsync(1, ["a"], s_long, Token);

        Assert.Equal(MutantStatus.Killed, last.Status);
        Assert.Equal((0, "a", false), host.Runs[^1]);
        Assert.Empty(host.Unchecked);
        Assert.False(host.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_verdict_in_doubt_is_checked_at_once_in_a_warm_host(bool broken)
    {
        // The first host does not stop after mutant 1, so nobody can tell whether it was right about mutant 2.
        var platforms = new FakePlatforms(new FakeTest("a", Runs: h =>
            h.ActiveMutant == 1 || (h.ProcessId == 102 && (broken || h.ActiveMutant == 2)) ? TestOutcome.Failed : TestOutcome.Passed))
        {
            Configure = h => h.Stoppable = h.ProcessId != 101,
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        Assert.Equal(MutantStatus.Survived, (await runner.RunMutantAsync(2, ["a"], s_long, Token)).Status);
        Assert.Equal(MutantStatus.Killed, (await runner.RunMutantAsync(1, ["a"], s_long, Token)).Status);
        Assert.Equal([2], await runner.FindDoubtfulVerdictsAsync(Token));

        MutantRunResult result = await runner.RunMutantAsync(2, ["a"], s_long, Token);

        FakeHost second = platforms.Hosts[1];
        Assert.Equal([(2, "a", true), (0, "a", false)], second.Runs);
        Assert.Empty(second.Unchecked);
        Assert.Equal(broken, second.Disposed);
        Assert.Equal(broken ? MutantStatus.Survived : MutantStatus.Killed, result.Status);
        Assert.Equal(broken ? [0, 0, 2] : [0, 0], platforms.Hosts.Select(h => h.MutantAtStart));
    }

    [Fact]
    public async Task Hosts_are_started_up_to_the_most_allowed_and_then_shared()
    {
        var release = new TaskCompletionSource();
        var platforms = new FakePlatforms(new FakeTest("a")) { Configure = h => h.BeforeRun = _ => release.Task };
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 1, maxConcurrency: 2), platforms);

        Task<MutantRunResult>[] runs = [.. Enumerable.Range(1, 3).Select(i => runner.RunMutantAsync(i, ["a"], s_long, Token))];
        Assert.Equal(2, runner.HostsStarted);
        release.SetResult();
        await Task.WhenAll(runs).WaitAsync(TimeSpan.FromMinutes(1), Token);

        Assert.Equal(2, runner.HostsStarted);
        Assert.Equal(3, platforms.Hosts.Sum(h => h.Runs.Count));
    }

    [Theory]
    [InlineData(2, null, 2)]
    [InlineData(2, 1, 2)]
    public async Task The_pool_never_shrinks_below_the_concurrency(int concurrency, int? max, int expected)
    {
        var release = new TaskCompletionSource();
        var platforms = new FakePlatforms(new FakeTest("a")) { Configure = h => h.BeforeRun = _ => release.Task };
        await using MtpTestRunner runner = NewRunner(Options(concurrency, max), platforms);

        Task<MutantRunResult>[] runs = [.. Enumerable.Range(1, 3).Select(i => runner.RunMutantAsync(i, ["a"], s_long, Token))];
        int started = runner.HostsStarted;
        release.SetResult();
        await Task.WhenAll(runs);

        Assert.Equal(expected, started);
    }

    [Fact]
    public async Task Warming_up_starts_the_hosts_that_are_missing()
    {
        var platforms = new FakePlatforms(new FakeTest("a"));
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 3), platforms);
        await runner.RunMutantAsync(1, ["a"], s_long, Token);
        Assert.Equal(1, runner.HostsStarted);

        await runner.WarmUpAsync(Token);
        await runner.WarmUpAsync(Token);

        Assert.Equal(3, runner.HostsStarted);
        // They are there to be used.
        await Task.WhenAll(Enumerable.Range(1, 3).Select(i => runner.RunMutantAsync(i, ["a"], s_long, Token))).WaitAsync(TimeSpan.FromMinutes(1), Token);
        Assert.Equal(3, runner.HostsStarted);
        Assert.Equal(3, Directory.GetFiles(Path.Combine(_output.Work, "control")).Length);
        Assert.True(File.Exists(Path.Combine(_output.Work, "control", "host-1.ctl")));
    }

    [Fact]
    public async Task A_start_that_fails_gives_its_place_back()
    {
        var platforms = new FakePlatforms(new FakeTest("a")) { MtpFails = start => start == 1 };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        await Assert.ThrowsAsync<HostFailedException>(() => runner.RunMutantAsync(1, ["a"], s_long, Token));

        Assert.Equal(MutantStatus.Survived, (await runner.RunMutantAsync(1, ["a"], s_long, Token).WaitAsync(TimeSpan.FromMinutes(1), Token)).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_project_that_does_not_start_in_server_mode_runs_on_VSTest_when_that_is_there(bool there)
    {
        var platforms = new FakePlatforms(new FakeTest("a")) { MtpFails = _ => true, HasVsTest = there };
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 2), platforms);

        if (!there)
        {
            await Assert.ThrowsAsync<HostFailedException>(() => runner.RunMutantAsync(1, ["a"], s_long, Token));
            Assert.False(runner.UsesVsTest);
            return;
        }

        await runner.RunMutantAsync(1, ["a"], s_long, freshHost: true, hitLimit: 6, Token);

        await runner.RunMutantAsync(1, ["a"], s_long, Token);

        Assert.True(runner.UsesVsTest);
        // Once is enough to know.
        Assert.Equal(["mtp Shop.Tests.dll", "vstest Shop.Tests.dll", "vstest Shop.Tests.dll"], platforms.Starts);
        Assert.Equal([1, 0], platforms.Hosts.Select(h => h.MutantAtStart));
    }

    [Fact]
    public async Task A_later_failure_to_start_does_not_change_the_platform()
    {
        var platforms = new FakePlatforms(new FakeTest("a")) { MtpFails = start => start == 2, HasVsTest = true };
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 2), platforms);
        await runner.RunMutantAsync(1, ["a"], s_long, Token);

        await Assert.ThrowsAsync<HostFailedException>(() => runner.WarmUpAsync(Token));

        Assert.False(runner.UsesVsTest);
    }

    [Fact]
    public async Task The_fallback_gets_a_page_with_the_mutant_and_its_limit()
    {
        // The failed start took its page with it.
        var limits = new List<(int, int)>();
        var platforms = new FakePlatforms(new FakeTest("a")) { MtpFails = _ => true, HasVsTest = true, Configure = h => limits.Add((h.ActiveMutant, h.HitLimit)) };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        await runner.WarmUpAsync(Token);

        Assert.Equal([(0, 0)], limits);
        Assert.Equal(MutantStatus.Survived, (await runner.RunMutantAsync(5, ["a"], s_long, Token)).Status);
    }

    [Fact]
    public async Task A_VSTest_project_starts_there()
    {
        var platforms = new FakePlatforms(new FakeTest("a")) { IsVsTest = true };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        await runner.RunCoveragePassAsync(Token);

        Assert.True(runner.UsesVsTest);
        Assert.Equal(["vstest Shop.Tests.dll"], platforms.Starts);
    }

    [Fact]
    public async Task The_sandbox_holds_the_mutated_assemblies_and_goes_with_the_runner()
    {
        string other = Path.Combine(_output.Root, "mutated", "Other.dll");
        await File.WriteAllTextAsync(other, "other", Token);
        var platforms = new FakePlatforms(new FakeTest("a"));

        await using (MtpTestRunner runner = NewRunner(Options(more: [other, _output.Mutated]), platforms))
        {
            await runner.RunMutantAsync(1, ["a"], s_long, Token);
            string sandbox = Path.Combine(_output.Work, TestSandbox.DirectoryName);
            Assert.Equal(Path.Combine(sandbox, "Shop.Tests.dll"), platforms.Hosts.Single().TestApplication);
            Assert.Equal("mutated", await File.ReadAllTextAsync(Path.Combine(sandbox, "Shop.dll"), Token));
        }

        Assert.True(platforms.Hosts.Single().Disposed);
        Assert.False(Directory.Exists(_output.Work));
    }

    [Fact]
    public async Task The_working_directory_can_be_kept()
    {
        await using (MtpTestRunner runner = NewRunner(Options(keep: true), new FakePlatforms(new FakeTest("a"))))
        {
            await runner.WarmUpAsync(Token);
        }

        Assert.True(Directory.Exists(_output.Work));
    }

    [Fact]
    public async Task A_disposed_runner_starts_nothing_and_waits_for_nothing()
    {
        var release = new TaskCompletionSource();
        var platforms = new FakePlatforms(new FakeTest("a")) { Configure = h => h.BeforeRun = _ => release.Task };
        MtpTestRunner runner = NewRunner(Options(), platforms);
        Task<MutantRunResult> running = runner.RunMutantAsync(1, ["a"], s_long, Token);
        Task<MutantRunResult> waiting = runner.RunMutantAsync(2, ["a"], s_long, Token);

        await runner.DisposeAsync();

        await Assert.ThrowsAsync<System.Threading.Channels.ChannelClosedException>(() => waiting.WaitAsync(TimeSpan.FromMinutes(1), Token));
        release.SetException(new HostFailedException("gone"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => running);
    }

    [Fact]
    public async Task The_run_settings_reach_every_host_and_the_fingerprint()
    {
        string file = Path.Combine(_output.Output, "shop.runsettings");
        await File.WriteAllTextAsync(file, "<RunSettings />", Token);
        RunSettings settings = RunSettings.Load(file);
        var platforms = new FakePlatforms(new FakeTest("a")) { IsVsTest = true };
        MtpTestRunnerOptions options = Options(fingerprints: Fingerprints("mark"));
        await using MtpTestRunner runner = NewRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = options.TestApplicationPath,
            MutatedAssemblyPath = options.MutatedAssemblyPath,
            MutantCount = options.MutantCount,
            WorkingDirectory = options.WorkingDirectory,
            Concurrency = 1,
            Dependencies = options.Dependencies,
            RunSettings = settings,
        }, platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Equal($"mark|runsettings={settings.Fingerprint}", Assert.Single(coverage.Tests).Fingerprint);
        Assert.Same(settings, Assert.Single(platforms.Settings));
    }

    [Fact]
    public async Task The_fingerprints_are_asked_for_by_test_and_by_the_files_of_the_mutants_that_a_test_reached()
    {
        ITestDependencies dependencies = Fingerprints("one", null);
        string?[][] reached = [];
        dependencies.WhenForAnyArgs(d => d.Fingerprints(null!, null!, null!, null!)).Do(call =>
        {
            var files = call.Arg<Func<int, IEnumerable<string>>>();
            reached = [[.. files(0)], [.. files(1)], [.. files(0)]];
        });
        var platforms = new FakePlatforms(
            new FakeTest("a", new() { [1] = 1, [2] = 1, [3] = 1 }) with { Discovered = new DiscoveredTest("a", "a", ClassName: "Shop.OrderTests", MethodName: "Adds") },
            new FakeTest("b", new() { [4] = 1 }) with { Discovered = new DiscoveredTest("b", "b", ClassName: "Shop.PriceTests") });
        MtpTestRunnerOptions options = Options();
        await using MtpTestRunner runner = NewRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = options.TestApplicationPath,
            MutatedAssemblyPath = options.MutatedAssemblyPath,
            MutantCount = options.MutantCount,
            WorkingDirectory = options.WorkingDirectory,
            Concurrency = 1,
            CoverageBatchSize = 1,
            Dependencies = Task.FromResult<ITestDependencies?>(dependencies),
            MutantFiles = new Dictionary<int, string> { [1] = "Order.cs", [2] = "Order.cs", [3] = "Line.cs", [5] = "Unused.cs" },
        }, platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Multiple(
            () => coverage.Tests.Select(t => t.Fingerprint).ShouldBe(["one", null]),
            () => reached.ShouldBe([["Order.cs", "Line.cs"], [], ["Order.cs", "Line.cs"]]),
            () => dependencies.Received(1).Fingerprints(
                Arg.Is<IReadOnlyList<TestName>>(t => t.SequenceEqual(new TestName[] { new("Shop.OrderTests", "Adds"), new("Shop.PriceTests", null) })),
                Arg.Is<IReadOnlyCollection<TestName>>(t => t.SequenceEqual(new TestName[] { new("Shop.OrderTests", "Adds"), new("Shop.PriceTests", null) })),
                Arg.Any<Func<int, IEnumerable<string>>>(),
                Arg.Is<IReadOnlyCollection<string>>(f => f.Count == 0)));
    }

    [Fact]
    public async Task Without_known_dependencies_no_test_has_a_fingerprint()
    {
        MtpTestRunnerOptions options = Options();
        await using MtpTestRunner runner = NewRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = options.TestApplicationPath,
            MutatedAssemblyPath = options.MutatedAssemblyPath,
            MutantCount = options.MutantCount,
            WorkingDirectory = options.WorkingDirectory,
            Concurrency = 1,
            Dependencies = Task.FromResult<ITestDependencies?>(null),
        }, new FakePlatforms(new FakeTest("a")));

        (await runner.RunCoveragePassAsync(Token)).Tests.ShouldHaveSingleItem().Fingerprint.ShouldBeNull();
    }

    [Fact]
    public async Task The_fingerprint_names_the_seed_when_a_property_library_was_fixed()
    {
        var inputs = new List<PropertyTestInputsResult>();
        var platforms = new FakePlatforms(new FakeTest("a"), new FakeTest("b"));

        async Task<string?[]> FingerprintsAsync(long? seed)
        {
            await using MtpTestRunner runner = NewRunner(Options(seed: seed, inputs: inputs, fingerprints: Fingerprints("mark", null)), platforms);
            return [.. (await runner.RunCoveragePassAsync(Token)).Tests.Select(t => t.Fingerprint)];
        }

        Assert.Equal(["mark", null], await FingerprintsAsync(7));
        Assert.Empty(inputs);

        string library = Path.Combine(_output.Output, "CsCheck.dll");
        await File.WriteAllTextAsync(library, "not an assembly", Token);
        Assert.Equal(["mark", null], await FingerprintsAsync(7));
        Assert.Equal(["CsCheck"], Assert.Single(inputs).Unsupported);
        inputs.Clear();

        PropertyLibraries.CompileCsCheck(library);
        Assert.Equal(["mark|seed=7", null], await FingerprintsAsync(7));
        Assert.Equal(["CsCheck"], Assert.Single(inputs).Fixed);
        inputs.Clear();

        Assert.Equal(["mark", null], await FingerprintsAsync(null));
        Assert.Empty(inputs);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(255, 1)]
    [InlineData(256, 1)]
    [InlineData(257, 2)]
    [InlineData(511, 2)]
    [InlineData(512, 2)]
    [InlineData(513, 3)]
    [InlineData(25600, 100)]
    [InlineData(25601, 100)]
    [InlineData(1000000, 100)]
    public void The_batch_grows_so_that_the_requests_stay_few(int tests, int size)
    {
        Assert.Equal(size, MtpTestRunner.CoverageBatchSizeFor(tests));
    }

    [Fact]
    public async Task Coverage_ends_when_it_is_given_up()
    {
        using var cancel = new CancellationTokenSource();
        var platforms = new FakePlatforms(new FakeTest("a"), new FakeTest("b"))
        {
            Configure = h => h.BeforeRun = _ => cancel.CancelAsync(),
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunCoveragePassAsync(cancel.Token));

        Assert.True(platforms.Hosts.Single().Runs.Count <= 1);
    }

    [Fact]
    public async Task Coverage_is_off_once_the_pass_is_over_and_each_state_mutant_is_named_once()
    {
        // Both tests fill a cache of their own with the same code.
        FakeTest Caches(string id) => new(id, new() { [1] = 1 }, host =>
        {
            host.Hit(2, host.State.Add(id) ? 1 : 0);
            return TestOutcome.Passed;
        });
        var platforms = new FakePlatforms(Caches("a"), Caches("b"));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Equal([2], coverage.ProcessStateMutantIds);
        Assert.False(platforms.Hosts.Single().Captures);
    }

    [Fact]
    public async Task One_test_that_passes_does_not_vouch_for_the_host()
    {
        // Mutant 3 breaks only what "a" needs.
        var platforms = new FakePlatforms(
            new FakeTest("a", Runs: host =>
            {
                if (host.ActiveMutant == 3)
                {
                    host.State.Add("broken");
                }

                return host.State.Contains("broken") ? TestOutcome.Failed : TestOutcome.Passed;
            }),
            FakeTest.Kills("b", 2));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunMutantAsync(2, ["b"], s_long, Token);
        await runner.RunMutantAsync(3, ["a"], s_long, Token);

        Assert.Equal([2, 3], await runner.FindDoubtfulVerdictsAsync(Token));
        // A verdict in doubt gets a process of its own, asked for or not.
        await runner.RunMutantAsync(2, ["b"], s_long, freshHost: true, Token);
        // The last host checks that "b" passes there without the mutant.
        Assert.Equal([2, 0], platforms.Hosts.TakeLast(2).Select(h => h.MutantAtStart));
    }

    [Fact]
    public async Task Verdicts_nobody_could_check_become_ones_of_a_broken_host_when_the_check_fails()
    {
        // The first host does not stop after mutant 1, so mutant 2 is in doubt; the second one is broken when it says it again.
        var platforms = new FakePlatforms(
            new FakeTest("a", Runs: h => h.ActiveMutant == 1 ? TestOutcome.Failed : TestOutcome.Passed),
            new FakeTest("b", Runs: h =>
            {
                bool broken = h.State.Contains("broken");
                h.State.Add("broken");
                return broken || h.ActiveMutant == 3 ? TestOutcome.Failed : TestOutcome.Passed;
            }))
        {
            Configure = h => h.Stoppable = h.ProcessId != 101,
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunMutantAsync(2, ["a"], s_long, Token);
        await runner.RunMutantAsync(1, ["a"], s_long, Token);
        await runner.RunMutantAsync(3, ["b"], s_long, Token);
        await runner.RunMutantAsync(2, ["a"], s_long, Token);

        Assert.Equal([2, 3], await runner.FindDoubtfulVerdictsAsync(Token));
        int started = runner.HostsStarted;
        await runner.RunMutantAsync(2, ["a"], s_long, Token);

        Assert.Equal(2, platforms.Hosts[^1].MutantAtStart);
        Assert.Equal(started + 1, runner.HostsStarted);
    }

    [Fact]
    public async Task A_fresh_host_takes_no_place_in_the_pool()
    {
        var release = new TaskCompletionSource();
        var platforms = new FakePlatforms(new FakeTest("a"));
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 2), platforms);
        await runner.RunMutantAsync(1, ["a"], s_long, freshHost: true, Token);
        platforms.Configure = h => h.BeforeRun = _ => release.Task;
        platforms.Hosts[0].BeforeRun = _ => release.Task;

        Task<MutantRunResult>[] runs = [.. Enumerable.Range(1, 3).Select(i => runner.RunMutantAsync(i, ["a"], s_long, Token))];
        int started = runner.HostsStarted;
        release.SetResult();
        await Task.WhenAll(runs).WaitAsync(TimeSpan.FromMinutes(1), Token);

        Assert.Equal(3, started);
        Assert.Equal(3, runner.HostsStarted);
    }

    [Fact]
    public async Task Hosts_that_are_still_starting_count()
    {
        var starts = new TaskCompletionSource();
        var platforms = new FakePlatforms(new FakeTest("a")) { StartsAfter = starts.Task };
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 3), platforms);

        Task<MutantRunResult>[] runs = [.. Enumerable.Range(1, 2).Select(i => runner.RunMutantAsync(i, ["a"], s_long, Token))];
        Task warm = runner.WarmUpAsync(Token);
        Task again = runner.WarmUpAsync(Token);
        Task<MutantRunResult> last = runner.RunMutantAsync(3, ["a"], s_long, Token);
        int started = runner.HostsStarted;
        starts.SetResult();
        await Task.WhenAll([.. runs, warm, again, last]).WaitAsync(TimeSpan.FromMinutes(1), Token);

        Assert.Equal(3, started);
        Assert.Equal(3, runner.HostsStarted);
    }

    [Fact]
    public async Task Whoever_waits_for_a_host_that_crashes_gets_a_new_one()
    {
        var crash = new TaskCompletionSource();
        var platforms = new FakePlatforms(new FakeTest("a")) { Configure = h => h.BeforeRun = host => host.ProcessId == 101 ? crash.Task : Task.CompletedTask };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        Task<MutantRunResult> crashes = runner.RunMutantAsync(1, ["a"], s_long, Token);
        Task<MutantRunResult> waits = runner.RunMutantAsync(2, ["a"], s_long, Token);
        Assert.Equal(1, runner.HostsStarted);

        crash.SetException(new HostFailedException("gone"));

        Assert.Equal(MutantStatus.Survived, (await crashes).Status);
        Assert.Equal(MutantStatus.Survived, (await waits.WaitAsync(TimeSpan.FromMinutes(1), Token)).Status);
        // The place that became free is used once: nobody else may start one beside it.
        Assert.Equal(MutantStatus.Survived, (await runner.RunMutantAsync(3, ["a"], s_long, Token)).Status);
        Assert.Empty(await runner.FindDoubtfulVerdictsAsync(Token));
        Assert.Equal(3, runner.HostsStarted);
    }

    [Fact]
    public async Task A_second_dispose_leaves_the_hosts_alone()
    {
        var platforms = new FakePlatforms(new FakeTest("a"));
        MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.WarmUpAsync(Token);

        await runner.DisposeAsync();
        await runner.DisposeAsync();

        Assert.Equal(1, platforms.Hosts.Single().Disposals);
    }

    [Fact]
    public async Task Hosts_start_and_end_on_several_threads_at_once()
    {
        const int Lanes = 4;
        const int Rounds = 6;
        using var together = new Barrier(Lanes);
        // Every host crashes, so each run starts two and takes them away.
        var platforms = new FakePlatforms(new FakeTest("a")) { Configure = h => h.BeforeRun = _ => throw new HostFailedException("gone") };
        await using MtpTestRunner runner = NewRunner(Options(concurrency: Lanes), platforms);

        await Task.WhenAll(Enumerable.Range(0, Lanes).Select(_ => Task.Factory.StartNew(() =>
        {
            for (int i = 0; i < Rounds; i++)
            {
                Assert.True(together.SignalAndWait(TimeSpan.FromSeconds(30)));
                Assert.Equal(MutantStatus.RuntimeError, runner.RunMutantAsync(1, ["a"], s_long, Token).GetAwaiter().GetResult().Status);
            }
        }, Token, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

        Assert.Equal(2 * Lanes * Rounds, runner.HostsStarted);
        Assert.Equal(2 * Lanes * Rounds, platforms.Hosts.Count);
        platforms.Configure = _ => { };
        await runner.WarmUpAsync(Token);
        // Every place is there again, and no more.
        Assert.Equal((2 * Lanes * Rounds) + Lanes, runner.HostsStarted);
    }

    [Fact]
    public async Task A_host_that_was_warmed_up_and_crashed_leaves_its_place()
    {
        var platforms = new FakePlatforms(new FakeTest("a")) { Configure = h => h.BeforeRun = host => host.ProcessId == 101 ? throw new HostFailedException("gone") : Task.CompletedTask };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.WarmUpAsync(Token);

        Assert.Equal(MutantStatus.Survived, (await runner.RunMutantAsync(1, ["a"], s_long, Token)).Status);

        Assert.Equal(MutantStatus.Survived, (await runner.RunMutantAsync(1, ["a"], s_long, Token).WaitAsync(TimeSpan.FromSeconds(30), Token)).Status);
    }

    [Fact]
    public async Task Warming_up_and_disposing_on_several_threads_at_once_happens_once()
    {
        const int Lanes = 4;
        using var together = new Barrier(Lanes);
        var starts = new TaskCompletionSource();
        var platforms = new FakePlatforms(new FakeTest("a")) { StartsAfter = starts.Task };
        MtpTestRunner runner = NewRunner(Options(concurrency: 2), platforms);

        Task AtOnceAsync(Func<Task> what) => Task.WhenAll(Enumerable.Range(0, Lanes).Select(_ => Task.Factory.StartNew(() =>
        {
            Assert.True(together.SignalAndWait(TimeSpan.FromSeconds(30)));
            what().GetAwaiter().GetResult();
        }, Token, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

        Task warm = AtOnceAsync(() => runner.WarmUpAsync(Token));
        starts.SetResult();
        await warm;
        Assert.Equal(2, runner.HostsStarted);

        await AtOnceAsync(() => runner.DisposeAsync().AsTask());
        Assert.Equal([1, 1], platforms.Hosts.Select(h => h.Disposals));
    }

    [Fact]
    public async Task Coverage_does_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        var platforms = new FakePlatforms([.. Enumerable.Range(1, 5).Select(i => FakeTest.Kills($"t{i}", i))]) { EndsLater = true };
        MtpTestRunnerOptions options = Options(concurrency: 2, batchSize: 1);
        await using MtpTestRunner runner = NewRunner(options, platforms);

        CoverageResult coverage = await context.CheckAsync(() => runner.RunCoveragePassAsync(Token));

        Assert.Multiple(
            () => coverage.Tests.Select(t => t.TestId).ShouldBe(["t1", "t2", "t3", "t4", "t5"]),
            () => runner.HostsStarted.ShouldBe(2));
    }

    [Fact]
    public async Task Coverage_with_hosts_that_are_lost_does_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1), FakeTest.Kills("b", 2))
        {
            EndsLater = true,
            Configure = h => h.BeforeRun = host => host.Runs.Count == 2 ? Task.FromException(new HostFailedException("gone")) : Task.CompletedTask,
        };
        await using MtpTestRunner runner = NewRunner(Options(batchSize: 1), platforms);

        CoverageResult coverage = await context.CheckAsync(() => runner.RunCoveragePassAsync(Token));

        Assert.All(coverage.Tests, t => t.Repeatable.ShouldBeFalse());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Mutants_do_not_come_back_to_the_callers_context(bool freshHost)
    {
        var context = new CallersContext();
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1), FakeTest.Kills("b", 2)) { EndsLater = true };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        // With one host, the second and third wait for it.
        MutantRunResult[] results = await context.CheckAsync(() => Task.WhenAll(
            runner.RunMutantAsync(1, ["a", "b"], s_long, freshHost, Token),
            runner.RunMutantAsync(2, ["a", "b"], s_long, freshHost, Token),
            runner.RunMutantAsync(3, ["a", "b"], s_long, freshHost, Token)));

        results.Select(r => r.Status).ShouldBe([MutantStatus.Killed, MutantStatus.Killed, MutantStatus.Survived]);
    }

    [Fact]
    public async Task Checking_and_ending_the_hosts_does_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1)) { EndsLater = true };
        MtpTestRunner runner = NewRunner(Options(concurrency: 2), platforms);

        await context.CheckAsync(() => runner.WarmUpAsync(Token));
        // An idle host takes the mutant at once, so the run is the first that this waits for.
        (await context.CheckAsync(() => runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, Token))).Status.ShouldBe(MutantStatus.Killed);
        (await context.CheckAsync(() => runner.FindDoubtfulVerdictsAsync(Token))).ShouldBeEmpty();
        await context.CheckAsync(() => runner.DisposeAsync().AsTask());

        Assert.All(platforms.Hosts, h => h.Disposed.ShouldBeTrue());
    }

    [Fact]
    public async Task A_broken_host_that_ends_does_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        var platforms = new FakePlatforms(new FakeTest("a", Runs: host => host.ActiveMutant == 1 || !host.State.Add("ran") ? TestOutcome.Failed : TestOutcome.Passed));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.RunMutantAsync(2, ["a"], s_long, freshHost: false, Token);
        await runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, Token);
        platforms.Hosts.ShouldHaveSingleItem().EndsLater = true;

        (await context.CheckAsync(() => runner.FindDoubtfulVerdictsAsync(Token))).ShouldBe([1, 2]);
    }

    [Fact]
    public async Task Giving_up_does_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1)) { Configure = h => h.BeforeDiscovery = _ => Task.FromException(new HostFailedException("gone")) };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        await runner.WarmUpAsync(Token);
        platforms.Hosts[0].DisposesLater = true;

        await context.ThrowsAsync<HostFailedException>(() => runner.RunCoveragePassAsync(Token));

        platforms.Hosts[0].Disposed.ShouldBeTrue();
    }

    [Fact]
    public async Task Giving_up_with_a_fresh_host_does_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1)) { Configure = h => h.DisposesLater = true };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        await context.ThrowsAsync<OperationCanceledException>(() => runner.RunMutantAsync(1, ["a"], s_long, freshHost: true, new CancellationToken(true)));

        platforms.Hosts.Single().Disposed.ShouldBeTrue();
    }

    [Fact]
    public async Task Starting_on_vstest_does_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1)) { EndsLater = true, HasVsTest = true, MtpFails = _ => true };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        await context.CheckAsync(() => runner.WarmUpAsync(Token));

        runner.UsesVsTest.ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Code_reached_only_the_second_time_counts_as_reached(bool vary)
    {
        var platforms = new FakePlatforms(
            new FakeTest("a", new() { [1] = 1 }, host =>
            {
                host.Hit(3, host.State.Add("a") ? 0 : 2);
                return TestOutcome.Passed;
            }),
            new FakeTest("b"));
        await using MtpTestRunner runner = NewRunner(Options(batchSize: 2, vary: vary), platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        // Where the counts vary anyway, chance may have reached it.
        Assert.Multiple(
            () => coverage.ProcessStateMutantIds.ShouldBe(vary ? [] : [3]),
            () => Assert.All(coverage.Tests, t => t.CoveredMutantIds.ShouldBe(vary ? [1] : [1, 3])),
            () => coverage.Tests[0].HitCounts!.ShouldBe(vary ? [1] : [1, 2]),
            () => coverage.Tests[1].HitCounts.ShouldBeNull());
    }

    [Fact]
    public async Task Code_reached_only_by_a_test_that_then_fails_does_not_count()
    {
        var platforms = new FakePlatforms(new FakeTest("a", new() { [1] = 1 }, host =>
        {
            bool first = host.State.Add("a");
            host.Hit(3, first ? 0 : 2);
            return first ? TestOutcome.Passed : TestOutcome.Failed;
        }));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Multiple(
            () => coverage.ProcessStateMutantIds.ShouldBeEmpty(),
            () => coverage.Tests.ShouldHaveSingleItem().CoveredMutantIds.ShouldBe([1]));
    }

    private const string Xunit = """
        namespace Xunit.v3
        {
            public class XunitTestFrameworkDiscoverer
            {
                public System.Reflection.Assembly TestAssembly;
                protected virtual System.Type[] GetExportedTypes() => TestAssembly.GetExportedTypes();
            }
        }
        """;

    [Fact]
    public async Task Only_the_test_that_was_not_found_is_looked_for_everywhere()
    {
        StandIns.Compile(Path.Combine(_output.Output, "xunit.v3.core.dll"), Xunit);
        var platforms = new FakePlatforms([.. new[] { "a", "b" }.Select(id => new FakeTest(
            id,
            new() { [1] = 1 },
            Runs: h => id == "a" ? TestOutcome.Failed : h.Classes!.ClassesOf([id]) != "" ? null : TestOutcome.Passed) { Discovered = new DiscoveredTest(id, id, ClassName: "Shop.Tests") })]);
        await using MtpTestRunner runner = NewRunner(Options(batchSize: 2), platforms);

        await runner.RunCoveragePassAsync(Token);

        FakeHost host = platforms.Hosts.Single();
        Assert.Multiple(
            () => host.Classes!.ClassesOf(["a"]).ShouldBe("Shop.Tests"),
            () => host.Classes!.ClassesOf(["b"]).ShouldBeEmpty(),
            // A failure says nothing of the tests after it.
            () => host.Runs.ShouldBe([(0, "a,b", false), (0, "a,b", false), (0, "a,b", false)]));
    }

    [Fact]
    public async Task A_test_that_names_no_class_is_not_run_again_when_it_reports_nothing()
    {
        StandIns.Compile(Path.Combine(_output.Output, "xunit.v3.core.dll"), Xunit);
        var platforms = new FakePlatforms(new FakeTest("a", Runs: _ => null));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        await runner.RunCoveragePassAsync(Token);

        platforms.Hosts.Single().Runs.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public async Task Classes_are_selected_for_xUnit_on_its_own_platform(bool vsTest, bool xunit, bool selected)
    {
        if (xunit)
        {
            StandIns.Compile(Path.Combine(_output.Output, "xunit.v3.core.dll"), Xunit);
        }

        var platforms = new FakePlatforms(new FakeTest("a")) { IsVsTest = vsTest };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        await runner.WarmUpAsync(Token);

        (platforms.Hosts.Single().Classes is not null).ShouldBe(selected);
    }

    [Fact]
    public async Task The_watch_starts_well_after_the_tests_should_have_ended()
    {
        await using MtpTestRunner runner = NewRunner(Options(), new FakePlatforms(new FakeTest("a") { Duration = TimeSpan.FromHours(1) }, new FakeTest("b") { Duration = TimeSpan.FromHours(2) }));
        runner.LoopWatchFor(["a"]).ShouldBeNull();
        await runner.RunCoveragePassAsync(Token);

        Assert.Multiple(
            () => runner.LoopWatchFor(["a", "b"])!.Value.After.ShouldBe(TimeSpan.FromHours(9) + TimeSpan.FromMilliseconds(250)),
            () => runner.LoopWatchFor(["unknown"])!.Value.After.ShouldBe(TimeSpan.FromMilliseconds(250)));
    }

    [Fact]
    public void The_limits_of_a_loop_are_a_hundred_times_what_the_tests_need()
    {
        TestCoverage Test(string id, int[] mutants, int[]? counts) => new(id, id, true, TimeSpan.Zero, mutants, HitCounts: counts);

        MtpTestRunner.LoopLimits([Test("a", [1, 2], [100, int.MaxValue]), Test("b", [1, 3], null), Test("c", [1], [1])], 3, 50, 200).ShouldBe([10_000, 10_100, int.MaxValue, 10_000, 10_000, 20_000]);
    }

    [Fact]
    public async Task Counting_runs_every_selected_test_once_and_keeps_the_host()
    {
        var platforms = new FakePlatforms(new FakeTest("a", Runs: _ => TestOutcome.Failed), new FakeTest("b"), new FakeTest("c"))
        {
            Configure = h => h.BeforeRun = host =>
            {
                host.Page.StartCoverage();
                host.Hit(2, 3);
                return Task.CompletedTask;
            },
        };
        await using MtpTestRunner runner = NewRunner(Options(leaveOut: t => t.Id == "c"), platforms);

        int[]? counts = await runner.CountAsync(Token);
        await runner.CountAsync(Token);

        Assert.Multiple(
            () => counts.ShouldNotBeNull().Sum().ShouldBe(3),
            () => platforms.Hosts.ShouldHaveSingleItem().Runs.ShouldBe([(0, "a,b", false), (0, "a,b", false)]));
    }

    [Fact]
    public async Task Counting_without_a_test_starts_no_run()
    {
        var platforms = new FakePlatforms(new FakeTest("a"));
        await using MtpTestRunner runner = NewRunner(Options(filter: "Name=x"), platforms);

        (await runner.CountAsync(Token)).ShouldBeNull();
        platforms.Hosts.Single().Runs.ShouldBeEmpty();
    }

    [Fact]
    public async Task Counting_that_fails_costs_the_host()
    {
        var platforms = new FakePlatforms(new FakeTest("a")) { Configure = h => h.BeforeRun = host => host.ProcessId == 101 ? throw new HostFailedException("gone") : Task.CompletedTask };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        await Should.ThrowAsync<HostFailedException>(() => runner.CountAsync(Token));
        (await Should.NotThrowAsync(() => runner.CountAsync(Token).WaitAsync(TimeSpan.FromSeconds(30), Token)).ContinueWith(_ => true, TaskScheduler.Default)).ShouldBeTrue();

        platforms.Hosts.Select(h => h.Disposed).ShouldBe([true, false]);
    }

    [Fact]
    public async Task Every_host_is_checked_before_the_doubtful_verdicts_are_named()
    {
        // Two hosts, each broken by mutant 3; the check of the second takes longer.
        var platforms = new FakePlatforms(new FakeTest("a", Runs: host =>
        {
            if (host.ActiveMutant == 3)
            {
                host.State.Add("broken");
            }

            return host.State.Count > 0 ? TestOutcome.Failed : TestOutcome.Passed;
        }))
        {
            Configure = h => h.BeforeRun = host => Task.Delay(host.ActiveMutant != 0 ? 0 : host.ProcessId == 101 ? 1 : 500, Token),
        };
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 2), platforms);
        await runner.WarmUpAsync(Token);
        for (int mutant = 1; mutant < 3; mutant++)
        {
            await runner.RunMutantAsync(mutant, ["a"], s_long, Token);
        }

        platforms.Hosts.Select(h => h.Runs.Count).ShouldBe([1, 1]);
        await runner.RunMutantAsync(3, ["a"], s_long, Token);
        await runner.RunMutantAsync(3, ["a"], s_long, Token);

        (await runner.FindDoubtfulVerdictsAsync(Token)).ShouldBe([1, 2, 3]);
    }

    [Fact]
    public async Task Warming_up_fails_when_one_host_does_not_start()
    {
        var platforms = new FakePlatforms(new FakeTest("a")) { MtpFails = start => start == 2 };
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 2), platforms);

        await Should.ThrowAsync<HostFailedException>(() => runner.WarmUpAsync(Token));
    }

    [Fact]
    public async Task The_runner_has_ended_when_every_host_has()
    {
        var ends = new TaskCompletionSource();
        var platforms = new FakePlatforms(new FakeTest("a")) { Configure = h => h.DisposesAfter = h.ProcessId == 102 ? ends.Task : Task.CompletedTask };
        MtpTestRunner runner = NewRunner(Options(concurrency: 2), platforms);
        await runner.WarmUpAsync(Token);

        Task ended = runner.DisposeAsync().AsTask();
        await Task.WhenAny(ended, Task.Delay(300, Token));
        ended.IsCompleted.ShouldBeFalse();
        ends.SetResult();

        await Should.NotThrowAsync(() => ended.WaitAsync(TimeSpan.FromSeconds(30), Token));
    }

    [Theory]
    [InlineData("TimeoutSettings", "mark|playwright=2500", PlaywrightTimeoutsResult.Shortened)]
    [InlineData("OtherSettings", "mark", PlaywrightTimeoutsResult.Unsupported)]
    [InlineData(null, "mark", null)]
    public async Task The_fingerprint_names_the_wait_that_Playwright_got(string? type, string fingerprint, PlaywrightTimeoutsResult? expected)
    {
        if (type is not null)
        {
            StandIns.Compile(Path.Combine(_output.Output, "Microsoft.Playwright.dll"), $"namespace Microsoft.Playwright.Core {{ public class {type} {{ public float Timeout() => 30000; }} }}");
        }

        PlaywrightTimeoutsResult? result = null;
        MtpTestRunnerOptions options = Options();
        await using MtpTestRunner runner = NewRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = options.TestApplicationPath,
            MutatedAssemblyPath = options.MutatedAssemblyPath,
            MutantCount = options.MutantCount,
            WorkingDirectory = options.WorkingDirectory,
            Concurrency = 1,
            Dependencies = Task.FromResult<ITestDependencies?>(Fingerprints("mark")),
            PlaywrightTimeout = TimeSpan.FromSeconds(2.5),
            PlaywrightTimeoutSet = r => result = r,
        }, new FakePlatforms(new FakeTest("a")));

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Multiple(
            () => coverage.Tests.ShouldHaveSingleItem().Fingerprint.ShouldBe(fingerprint),
            () => result.ShouldBe(expected));
    }

    [Fact]
    public async Task No_more_hosts_start_than_memory_allows()
    {
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1));
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 6, memory: Memory.For(hosts: 3).Shared), platforms);

        await Should.NotThrowAsync(() => runner.WarmUpAsync(Token));
        MutantRunResult[] results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => runner.RunMutantAsync(1, ["a"], s_long, Token)));

        Assert.Multiple(
            () => platforms.Hosts.Count.ShouldBe(3),
            () => results.ShouldAllBe(r => r.Status == MutantStatus.Killed));
    }

    [Fact]
    public async Task A_test_project_without_a_host_gets_the_place_of_an_idle_one_of_another()
    {
        Memory memory = Memory.For(hosts: 2);
        var unitHosts = new FakePlatforms(FakeTest.Kills("a", 1));
        var integrationHosts = new FakePlatforms(FakeTest.Kills("b", 1));
        await using MtpTestRunner unit = NewRunner(Options(concurrency: 4, memory: memory.Shared), unitHosts);
        using var output = new FakeOutput();
        await using MtpTestRunner integration = NewRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = output.Application,
            MutatedAssemblyPath = output.Mutated,
            MutantCount = 5,
            WorkingDirectory = output.Work,
            Concurrency = 4,
            Memory = memory.Shared,
        }, integrationHosts);
        await unit.WarmUpAsync(Token);
        unitHosts.Hosts.Count.ShouldBe(2);

        MutantRunResult result = await integration.RunMutantAsync(1, ["b"], s_long, Token);

        Assert.Multiple(
            () => result.Status.ShouldBe(MutantStatus.Killed),
            () => unitHosts.Hosts.Count(h => h.Disposed).ShouldBe(1),
            () => memory.Shared.Running.ShouldBe(2));
        // The one that is left still works.
        (await unit.RunMutantAsync(1, ["a"], s_long, Token)).Status.ShouldBe(MutantStatus.Killed);
    }

    [Fact]
    public async Task A_place_that_comes_free_without_a_word_is_still_found()
    {
        // Another test project keeps the only place in memory, so the first host here waits for it, with the one place of the pool.
        Memory memory = Memory.For(hosts: 1);
        HostMemory.Pool other = memory.Shared.Join(() => Task.FromResult(false));
        other.Starting();
        other.Started(1_000_000);
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1));
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 1, memory: memory.Shared), platforms);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<MutantRunResult> first = runner.RunMutantAsync(1, ["a"], s_long, stop.Token);
        Task<MutantRunResult> second = runner.RunMutantAsync(1, ["a"], s_long, freshHost: true, hitLimit: 0, Token);
        await Task.Delay(50, Token);

        await stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => first);
        (await second.WaitAsync(TimeSpan.FromSeconds(30), Token)).Status.ShouldBe(MutantStatus.Killed);
    }

    [Fact]
    public async Task A_host_that_is_done_ends_when_memory_has_become_short()
    {
        Memory memory = Memory.For(hosts: 3);
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1));
        await using MtpTestRunner runner = NewRunner(Options(concurrency: 3, memory: memory.Shared), platforms);
        await runner.WarmUpAsync(Token);
        memory.Used += 200;

        await runner.RunMutantAsync(1, ["a"], s_long, Token);

        Assert.Multiple(
            () => platforms.Hosts.Count(h => h.Disposed).ShouldBe(1),
            () => memory.Shared.Running.ShouldBe(2),
            // It was asked whether the test passes without the mutant before it went.
            () => runner.UncheckedVerdicts.ShouldBeEmpty());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(MtpTestRunner.MaxLost - 1)]
    public async Task A_mutant_whose_host_the_system_ended_is_tested_again(int times)
    {
        var memory = new Memory();
        int runs = 0;
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1))
        {
            Configure = h => h.BeforeRun = _ =>
            {
                if (++runs <= times)
                {
                    memory.Kills++;
                    throw new HostFailedException("gone");
                }

                return Task.CompletedTask;
            },
        };
        await using MtpTestRunner runner = NewRunner(Options(memory: memory.Shared), platforms);

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, Token);

        Assert.Multiple(
            () => result.Status.ShouldBe(MutantStatus.Killed),
            () => platforms.Hosts.Count.ShouldBe(times + 1));
    }

    [Fact]
    public async Task A_host_that_crashes_by_itself_is_a_runtime_error()
    {
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1)) { Configure = h => h.BeforeRun = _ => throw new HostFailedException("gone") };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        (await runner.RunMutantAsync(1, ["a"], s_long, Token)).Status.ShouldBe(MutantStatus.RuntimeError);
        platforms.Hosts.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Hosts_that_the_system_ends_again_and_again_end_the_run_with_the_reason(bool coverage)
    {
        var memory = new Memory { Total = 1000 };
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1))
        {
            Configure = h => h.BeforeRun = _ =>
            {
                memory.Kills++;
                throw new HostFailedException("gone");
            },
        };
        await using MtpTestRunner runner = NewRunner(Options(memory: memory.Shared), platforms);

        if (!coverage)
        {
            // One or two mutants can be the reason themselves.
            for (int i = 0; i < MtpTestRunner.MaxLostInARow - 1; i++)
            {
                MutantRunResult lost = await runner.RunMutantAsync(1, ["a"], s_long, Token);
                (lost.Status, lost.Reason).ShouldBe((MutantStatus.RuntimeError, MtpTestRunner.OutOfMemoryReason));
            }
        }

        (await Should.ThrowAsync<NotEnoughMemoryException>(() => coverage ? runner.RunCoveragePassAsync(Token) : runner.RunMutantAsync(1, ["a"], s_long, Token)))
            .Message.ShouldStartWith("Not enough memory: the system ended test processes again and again, also with only 1 at a time.");
    }

    [Fact]
    public async Task Mutants_that_fill_the_memory_do_not_end_the_run_while_others_run()
    {
        var memory = new Memory { Total = 1000 };
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1))
        {
            Configure = h => h.BeforeRun = host =>
            {
                if (host.ActiveMutant == 2)
                {
                    memory.Kills++;
                    throw new HostFailedException("gone");
                }

                return Task.CompletedTask;
            },
        };
        await using MtpTestRunner runner = NewRunner(Options(memory: memory.Shared), platforms);

        var verdicts = new List<MutantStatus>();
        await Should.NotThrowAsync(async () =>
        {
            for (int i = 0; i < MtpTestRunner.MaxLostInARow + 1; i++)
            {
                verdicts.Add((await runner.RunMutantAsync(2, ["a"], s_long, Token)).Status);
                verdicts.Add((await runner.RunMutantAsync(1, ["a"], s_long, Token)).Status);
            }
        });

        verdicts.Distinct().ShouldBe([MutantStatus.RuntimeError, MutantStatus.Killed]);
    }

    [Fact]
    public async Task A_batch_of_the_coverage_pass_whose_host_the_system_ended_runs_again()
    {
        var memory = new Memory();
        int runs = 0;
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1), FakeTest.Kills("b", 2))
        {
            Configure = h => h.BeforeRun = _ =>
            {
                if (++runs == 1)
                {
                    memory.Kills++;
                    throw new HostFailedException("gone");
                }

                return Task.CompletedTask;
            },
        };
        await using MtpTestRunner runner = NewRunner(Options(memory: memory.Shared), platforms);
        CoverageResult? coverage = null;

        await Should.NotThrowAsync(async () => coverage = await runner.RunCoveragePassAsync(Token));

        Assert.Multiple(
            () => coverage!.Tests.Select(t => t.TestId).ShouldBe(["a", "b"]),
            () => coverage!.Tests.ShouldAllBe(t => t.Passed),
            () => coverage!.Tests.Select(t => t.CoveredMutantIds.Single()).ShouldBe([1, 2]));
    }

    [Fact]
    public async Task Verdicts_are_unchecked_until_the_host_has_been_looked_at()
    {
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1), FakeTest.Kills("b", 2));
        await using MtpTestRunner runner = NewRunner(Options(), platforms);
        runner.UncheckedVerdicts.ShouldBeEmpty();
        await runner.RunMutantAsync(1, ["a"], s_long, Token);
        await runner.RunMutantAsync(3, ["b"], s_long, Token);

        runner.UncheckedVerdicts.Order().ShouldBe([1, 3]);
        await runner.FindDoubtfulVerdictsAsync(Token);

        runner.UncheckedVerdicts.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_host_whose_tests_are_given_up_is_not_used_again()
    {
        using var stop = new CancellationTokenSource();
        var platforms = new FakePlatforms(FakeTest.Kills("a", 1))
        {
            Configure = h => h.BeforeRun = host =>
            {
                if (host.ActiveMutant != 1)
                {
                    return Task.CompletedTask;
                }

                stop.Cancel();
                return Task.Delay(Timeout.Infinite, CancellationToken.None);
            },
        };
        await using MtpTestRunner runner = NewRunner(Options(), platforms);

        await Should.ThrowAsync<OperationCanceledException>(() => runner.RunMutantAsync(1, ["a"], s_long, stop.Token));

        Assert.Multiple(
            () => platforms.Hosts.ShouldHaveSingleItem().Disposed.ShouldBeTrue(),
            () => runner.UncheckedVerdicts.ShouldBeEmpty());
    }
}

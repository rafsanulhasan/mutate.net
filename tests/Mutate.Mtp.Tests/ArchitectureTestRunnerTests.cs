using MutateNet.Testing;
using MutateNet.Core;
using MutateNet.Mtp.Dependencies;

namespace MutateNet.Mtp.Tests;

/// <summary>Architecture mutants, on hosts in this process that read the assembly in their sandbox.</summary>
public sealed class ArchitectureTestRunnerTests : IDisposable
{
    private static readonly TimeSpan s_long = TimeSpan.FromMinutes(5);
    private readonly FakeOutput _output = new();
    private readonly List<string> _assemblies = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _output.Dispose();

    private sealed class Variants(string name, int[] ids, bool symbols = false) : IAssemblyVariants
    {
        public List<string> Originals { get; } = [];

        public string AssemblyFileName => name;

        public IReadOnlyCollection<int> MutantIds => ids;

        public (byte[] Assembly, byte[]? Symbols) Create(int mutantId, string assemblyPath)
        {
            Originals.Add(assemblyPath);
            return ([.. $"mutant {mutantId}".Select(c => (byte)c)], symbols ? [.. $"pdb {mutantId}".Select(c => (byte)c)] : null);
        }
    }

    private ArchitectureTestRunner NewRunner(ITestPlatforms platforms, IReadOnlyList<IAssemblyVariants>? variants = null, int concurrency = 1, string? filter = null,
        RunTimings? timings = null, bool keep = false, RunSettings? settings = null, ITestDependencies? dependencies = null) =>
        new(new ArchitectureTestRunnerOptions
        {
            TestApplicationPath = _output.Application,
            Variants = variants ?? [new Variants("Shop.dll", [2, 1])],
            IsArchitectureTest = t => t.DisplayName.StartsWith("rule", StringComparison.Ordinal),
            WorkingDirectory = _output.Work,
            Concurrency = concurrency,
            Dependencies = dependencies is null ? null : Task.FromResult<ITestDependencies?>(dependencies),
            TestFilter = filter is null ? null : TestFilter.Parse(filter),
            RunSettings = settings,
            BaselineTimeout = s_long,
            Timings = timings,
            KeepWorkingDirectory = keep,
        }, platforms);

    private string Read(FakeHost host, string file = "Shop.dll")
    {
        string path = Path.Combine(Path.GetDirectoryName(host.TestApplication)!, file);
        string text = File.Exists(path) ? File.ReadAllText(path) : "none";
        lock (_assemblies)
        {
            _assemblies.Add(text);
        }

        return text;
    }

    /// <summary>A rule that the assembly of <paramref name="mutant"/> breaks.</summary>
    private FakeTest Rule(string id, int mutant, string? name = null, string? message = "broken") =>
        new(id, Runs: host => Read(host) == $"mutant {mutant}" ? TestOutcome.Failed : TestOutcome.Passed) { Discovered = new DiscoveredTest(id, name ?? "rule " + id), Message = message };

    [Fact]
    public void The_options_have_defaults()
    {
        var options = new ArchitectureTestRunnerOptions { TestApplicationPath = "a", Variants = [], IsArchitectureTest = _ => true, WorkingDirectory = "w" };

        Assert.Equal(Math.Max(1, Environment.ProcessorCount / 2), options.Concurrency);
        Assert.Equal(TimeSpan.FromMinutes(5), options.BaselineTimeout);
        Assert.Throws<ArgumentNullException>(() => new ArchitectureTestRunner(null!));
    }

    [Fact]
    public async Task Every_architecture_test_covers_every_architecture_mutant()
    {
        string file = Path.Combine(_output.Output, "shop.runsettings");
        await File.WriteAllTextAsync(file, "<RunSettings />", Token);
        RunSettings settings = RunSettings.Load(file);
        var timings = new RunTimings();
        var platforms = new FakePlatforms(
            Rule("b", 1) with { Duration = TimeSpan.FromSeconds(3) },
            new FakeTest("d", Runs: _ => TestOutcome.Failed) { Message = "too many", Discovered = new DiscoveredTest("d", "rule d") },
            new FakeTest("c", Runs: _ => null) { Discovered = new DiscoveredTest("c", "rule c") },
            new FakeTest("a", Runs: _ => TestOutcome.Skipped) { Message = "not today", Discovered = new DiscoveredTest("a", "rule d", FilePath: "Rules.cs") },
            new FakeTest("other"));
        ITestDependencies dependencies = Substitute.For<ITestDependencies>();
        dependencies.Whole.Returns("mark");
        await using ArchitectureTestRunner runner = NewRunner(platforms, timings: timings, settings: settings, dependencies: dependencies);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Equal(["b", "c", "a", "d"], coverage.Tests.Select(t => t.TestId));
        Assert.Equal(["rule b", "rule c", "rule d", "rule d"], coverage.Tests.Select(t => t.DisplayName));
        Assert.Equal([true, false, true, false], coverage.Tests.Select(t => t.Passed));
        Assert.Equal([null, null, null, "too many"], coverage.Tests.Select(t => t.FailureMessage));
        Assert.Equal([TimeSpan.FromSeconds(3), TimeSpan.Zero], coverage.Tests.Take(2).Select(t => t.Duration));
        Assert.All(coverage.Tests, t => Assert.Equal([1, 2], t.CoveredMutantIds));
        Assert.All(coverage.Tests, t => Assert.False(t.Repeatable));
        // A rule can look at every type, so all have the one of the whole application.
        Assert.All(coverage.Tests, t => Assert.Equal($"mark|runsettings={settings.Fingerprint}", t.Fingerprint));
        Assert.Equal([null, null, "Rules.cs", null], coverage.Tests.Select(t => t.SourceFile));
        Assert.Empty(coverage.StaticMutantIds);
        FakeHost host = platforms.Hosts.Single();
        Assert.Equal([(0, "b,c,a,d", false)], host.Runs);
        Assert.True(host.Disposed);
        Assert.Equal(["original"], _assemblies);
        Assert.Equal(1, timings["host start (architecture)"]!.Count);
        Assert.Equal(Path.Combine(_output.Work, "1", "sandbox", "Shop.Tests.dll"), host.TestApplication);
    }

    [Theory]
    [InlineData("Name~c", new[] { "c" })]
    [InlineData("Name~x", new string[0])]
    public async Task The_filter_applies_to_architecture_tests_too(string filter, string[] expected)
    {
        var platforms = new FakePlatforms(Rule("b", 1), Rule("c", 1));
        await using ArchitectureTestRunner runner = NewRunner(platforms, filter: filter);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Equal(expected, coverage.Tests.Select(t => t.TestId));
        Assert.Empty(coverage.StaticMutantIds);
        Assert.Equal(expected.Length, platforms.Hosts.Single().Runs.Count);
    }

    [Fact]
    public async Task Nothing_starts_without_mutants_in_the_output()
    {
        var platforms = new FakePlatforms(Rule("a", 1));
        await using ArchitectureTestRunner runner = NewRunner(platforms, [new Variants("Other.dll", [1])]);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        Assert.Empty(coverage.Tests);
        Assert.Empty(coverage.StaticMutantIds);
        Assert.Equal(new MutantRunResult(MutantStatus.Survived, null, TimeSpan.Zero), await runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, Token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => runner.RunMutantAsync(1, null!, s_long, freshHost: false, Token));

        Assert.Empty(platforms.Starts);
    }

    [Fact]
    public async Task Each_mutant_is_an_assembly_put_in_place_for_a_process_of_its_own()
    {
        await File.WriteAllTextAsync(Path.Combine(_output.Output, "Shop.pdb"), "original pdb", Token);
        var symbols = new List<string>();
        var platforms = new FakePlatforms(Rule("a", 1), Rule("b", 1), Rule("c", 5)) { Configure = h => symbols.Add(File.ReadAllText(Path.Combine(Path.GetDirectoryName(h.TestApplication)!, "Shop.pdb"))) };
        var variants = new Variants("Shop.dll", [1, 2], symbols: true);
        await using ArchitectureTestRunner runner = NewRunner(platforms, [variants, new Variants("Other.dll", [9])], keep: true);
        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        string[] tests = [.. coverage.Tests.Select(t => t.TestId)];
        _assemblies.Clear();

        MutantRunResult killed = await runner.RunMutantAsync(1, ["c", "b", "a"], s_long, freshHost: false, Token);
        MutantRunResult survived = await runner.RunMutantAsync(2, tests, s_long, freshHost: false, Token);
        MutantRunResult original = await runner.RunMutantAsync(0, ["a"], s_long, freshHost: false, Token);
        MutantRunResult foreign = await runner.RunMutantAsync(9, ["a"], s_long, freshHost: false, Token);

        Assert.Equal((MutantStatus.Killed, "a"), (killed.Status, killed.KillingTestId));
        Assert.True(killed.Duration > TimeSpan.Zero);
        Assert.Equal((MutantStatus.Survived, null), (survived.Status, survived.KillingTestId));
        Assert.True(survived.Duration > TimeSpan.Zero);
        Assert.Equal(MutantStatus.Survived, original.Status);
        Assert.Equal(TimeSpan.Zero, foreign.Duration);
        Assert.Equal(["mutant 1", "mutant 1", "mutant 1", "mutant 2", "mutant 2", "mutant 2", "original"], _assemblies);
        Assert.Equal(["original pdb", "pdb 1", "pdb 2", "original pdb"], symbols);
        Assert.Equal(Enumerable.Repeat(Path.Combine(_output.Output, "Shop.dll"), 2), variants.Originals);
        Assert.Equal([false, true, true, true], platforms.Hosts.Select(h => h.Runs.Single().Stops));
        // The sandbox knows its tests from the first time.
        Assert.Equal([1, 0, 0, 0], platforms.Hosts.Select(h => h.Discoveries));
        Assert.All(platforms.Hosts, h => Assert.True(h.Disposed));
        // One sandbox, given back as it was, with a page for each process.
        Assert.Equal(["1"], Directory.GetDirectories(_output.Work).Select(Path.GetFileName));
        Assert.Equal(["host-0.ctl", "host-1.ctl", "host-2.ctl", "host-3.ctl"], Directory.GetFiles(Path.Combine(_output.Work, "1")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("original", await File.ReadAllTextAsync(Path.Combine(_output.Output, "Shop.dll"), Token));
        Assert.Equal("original pdb", await File.ReadAllTextAsync(Path.Combine(_output.Output, "Shop.pdb"), Token));
    }

    [Theory]
    [InlineData("System.TypeLoadException: x", MutantStatus.RuntimeError)]
    [InlineData("broken rule", MutantStatus.Killed)]
    [InlineData(null, MutantStatus.Killed)]
    public async Task A_failure_to_load_the_assembly_says_nothing_of_the_rule(string? message, MutantStatus expected)
    {
        await using ArchitectureTestRunner runner = NewRunner(new FakePlatforms(Rule("a", 1, message: message)));
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, Token);

        Assert.Equal(expected, result.Status);
        Assert.Equal(expected == MutantStatus.Killed ? null : "The changed assembly could not be used: System.TypeLoadException: x", result.Reason);
        Assert.Equal(expected == MutantStatus.Killed ? "a" : null, result.KillingTestId);
        Assert.True(result.Duration > TimeSpan.Zero);
    }

    [Fact]
    public async Task A_broken_rule_counts_beside_a_failure_to_load()
    {
        await using ArchitectureTestRunner runner = NewRunner(new FakePlatforms(Rule("a", 1, message: "BadImageFormatException"), Rule("b", 1)));
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult result = await runner.RunMutantAsync(1, ["a", "b"], s_long, freshHost: false, Token);

        Assert.Equal((MutantStatus.Killed, "b"), (result.Status, result.KillingTestId));
    }

    [Theory]
    [InlineData("TypeLoadException", true)]
    [InlineData("BadImageFormatException", true)]
    [InlineData("MissingMethodException", true)]
    [InlineData("MissingFieldException", true)]
    [InlineData("TypeAccessException", true)]
    [InlineData("MethodAccessException", true)]
    [InlineData("FileLoadException", true)]
    [InlineData("InvalidProgramException", true)]
    [InlineData("InvalidOperationException", false)]
    [InlineData(null, false)]
    public void Failures_to_load_are_known_by_their_exception(string? name, bool expected)
    {
        Assert.Equal(expected, ArchitectureTestRunner.IsLoadFailure(name is null ? null : $"System.{name}: x"));
    }

    [Fact]
    public async Task A_run_without_results_is_an_error()
    {
        await using ArchitectureTestRunner runner = NewRunner(new FakePlatforms(new FakeTest("a", Runs: _ => null) { Discovered = new DiscoveredTest("a", "rule") }));
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, Token);

        Assert.Equal((MutantStatus.RuntimeError, null), (result.Status, result.Reason));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_run_that_hangs_or_crashes_gives_its_sandbox_back(bool hangs)
    {
        var platforms = new FakePlatforms(Rule("a", 1))
        {
            Configure = h => h.BeforeRun = host => host.ProcessId != 102 ? Task.CompletedTask : hangs ? Task.Delay(Timeout.Infinite, Token) : throw new HostFailedException("gone"),
        };
        await using ArchitectureTestRunner runner = NewRunner(platforms);
        await runner.RunCoveragePassAsync(Token);

        MutantRunResult result = await runner.RunMutantAsync(1, ["a"], TimeSpan.FromMilliseconds(20), freshHost: false, Token);
        _assemblies.Clear();
        MutantRunResult next = await runner.RunMutantAsync(0, ["a"], s_long, freshHost: false, Token).WaitAsync(TimeSpan.FromMinutes(1), Token);

        Assert.Equal(hangs ? new MutantRunResult(MutantStatus.Timeout, null, TimeSpan.FromMilliseconds(20)) : new MutantRunResult(MutantStatus.RuntimeError, null, TimeSpan.Zero), result);
        Assert.Equal(MutantStatus.Survived, next.Status);
        Assert.Equal(["original"], _assemblies);
    }

    [Fact]
    public async Task Sandboxes_find_their_own_ids_for_the_same_tests()
    {
        // Ids that depend on the sandbox, as xUnit's do; two tests share a name and are told apart by their lines, then ids.
        var release = new TaskCompletionSource();
        int started = 0;
        var platforms = new OwnIds(sandbox =>
        [
            new FakeTest($"{sandbox}-z") { Discovered = new DiscoveredTest($"{sandbox}-z", "rule", LineStart: 1) },
            new FakeTest($"{sandbox}-y", Runs: h => Read(h) == "mutant 1" ? TestOutcome.Failed : TestOutcome.Passed) { Discovered = new DiscoveredTest($"{sandbox}-y", "rule", LineStart: 2) },
            new FakeTest($"{sandbox}-x") { Discovered = new DiscoveredTest($"{sandbox}-x", "rule", LineStart: 2) },
        ], host => host.BeforeRun = _ =>
        {
            if (host.Runs.Count == 1 && Volatile.Read(ref started) > 0 && Interlocked.Increment(ref started) == 3)
            {
                release.SetResult();
            }

            return started == 0 ? Task.CompletedTask : release.Task;
        });
        await using ArchitectureTestRunner runner = NewRunner(platforms, concurrency: 2);
        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        string[] ids = [.. coverage.Tests.Select(t => t.TestId)];
        Assert.Equal(["1-x", "1-y", "1-z"], ids);
        started = 1;

        MutantRunResult[] results = await Task.WhenAll(
            Task.Run(() => runner.RunMutantAsync(1, ids, s_long, freshHost: false, Token), Token),
            Task.Run(() => runner.RunMutantAsync(1, ids, s_long, freshHost: false, Token), Token)).WaitAsync(TimeSpan.FromMinutes(1), Token);

        Assert.All(results, r => Assert.Equal((MutantStatus.Killed, "1-y"), (r.Status, r.KillingTestId)));
        Assert.Equal(["1-x,1-y,1-z", "2-x,2-y,2-z"], platforms.Runs.Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Of_tests_with_the_same_name_the_first_by_line_and_id_kills()
    {
        FakeTest Broken(string id, string name, int line) =>
            new(id, Runs: host => Read(host) == "original" ? TestOutcome.Passed : TestOutcome.Failed) { Discovered = new DiscoveredTest(id, "rule", LineStart: line) { ReportName = name } };
        await using ArchitectureTestRunner runner = NewRunner(new FakePlatforms(Broken("a", "r", 9), Broken("c", "r", 2), Broken("b", "r", 2), Broken("0", "ra", 1)));
        await runner.RunCoveragePassAsync(Token);

        async Task<string?> KillerAsync(params string[] ids) => (await runner.RunMutantAsync(1, ids, s_long, freshHost: false, Token)).KillingTestId;

        Assert.Equal("b", await KillerAsync("0", "a", "c", "b"));
        // The further ones have a number behind the name, and come after every name.
        Assert.Equal("0", await KillerAsync("0", "a", "c"));
        Assert.Equal("c", await KillerAsync("a", "c"));
    }

    [Fact]
    public async Task Runs_at_the_same_time_have_a_sandbox_each_and_a_further_one_waits_for_it()
    {
        // Two runs could only get the same sandbox when they ask in the same moment, so there are several rounds.
        for (int round = 0; round < 10; round++)
        {
            using var together = new Barrier(3);
            using var stop = new CancellationTokenSource();
            bool wait = false;
            var inUse = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
            int shared = 0;
            var platforms = new FakePlatforms(new FakeTest("a", Runs: host =>
            {
                if (!inUse.TryAdd(host.TestApplication, true))
                {
                    Interlocked.Increment(ref shared);
                    stop.Cancel();
                }

                Assert.True(!wait || together.SignalAndWait(TimeSpan.FromSeconds(30), stop.Token));
                inUse.TryRemove(host.TestApplication, out _);
                return TestOutcome.Passed;
            }) { Discovered = new DiscoveredTest("a", "rule") });
            await using ArchitectureTestRunner runner = NewRunner(platforms, concurrency: 3);
            await runner.RunCoveragePassAsync(Token);
            wait = true;

            // Threads of their own that spin to a common start: waking them one after another would keep them apart.
            int ready = 0;
            Task<MutantRunResult>[] runs = [.. Enumerable.Range(0, 6).Select(_ => Task.Factory.StartNew(() =>
            {
                Interlocked.Increment(ref ready);
                SpinWait.SpinUntil(() => Volatile.Read(ref ready) == 6);
                return runner.RunMutantAsync(0, ["a"], s_long, freshHost: false, Token);
            }, Token, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap())];
            foreach (Task run in runs)
            {
                // The others would wait for one that failed.
                _ = run.ContinueWith(_ => stop.Cancel(), CancellationToken.None, TaskContinuationOptions.NotOnRanToCompletion, TaskScheduler.Default);
            }

            await Task.WhenAny(Task.WhenAll(runs), Task.Delay(Timeout.Infinite, stop.Token)).WaitAsync(TimeSpan.FromMinutes(1), Token);
            Assert.Equal(0, shared);
            MutantRunResult[] results = await Task.WhenAll(runs);

            Assert.All(results, r => Assert.Equal(MutantStatus.Survived, r.Status));
            Assert.Equal(["1", "2", "3"], Directory.GetDirectories(_output.Work).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task Writing_a_file_that_is_still_in_use_is_tried_again_for_a_while()
    {
        int writes = 0;
        int waits = 0;
        Task Wait()
        {
            waits++;
            return Task.CompletedTask;
        }

        await ArchitectureTestRunner.RetryAsync(() => ++writes < 3 ? throw (writes == 1 ? new IOException() : new UnauthorizedAccessException()) : Task.CompletedTask, Wait);
        Assert.Equal((3, 2), (writes, waits));

        (writes, waits) = (0, 0);
        await Assert.ThrowsAsync<IOException>(() => ArchitectureTestRunner.RetryAsync(() => ++writes > 40 ? Task.CompletedTask : throw new IOException(), Wait));
        Assert.Equal((21, 20), (writes, waits));

        (writes, waits) = (0, 0);
        await Assert.ThrowsAsync<NotSupportedException>(() => ArchitectureTestRunner.RetryAsync(() => ++writes > 1 ? Task.CompletedTask : throw new NotSupportedException(), Wait));
        Assert.Equal((1, 0), (writes, waits));
    }

    /// <summary>Hosts whose tests depend on the number of their sandbox.</summary>
    private sealed class OwnIds(Func<string, FakeTest[]> tests, Action<FakeHost> configure) : ITestPlatforms
    {
        private readonly List<FakeHost> _hosts = [];

        public IEnumerable<string> Runs => _hosts.SelectMany(h => h.Runs).Select(r => r.Tests);

        public bool IsVsTestProject(string testApplication) => false;

        public bool HasVsTestHost(string testApplication) => false;

        public TimeSpan? CpuTime(int processId) => null;

        public Task<TestHost> StartMtpAsync(string testApplication, ControlPage page, RunSettings? settings, CancellationToken cancellationToken)
        {
            string sandbox = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(testApplication)!)!);
            var host = new FakeHost(page, testApplication, 1, tests(sandbox));
            configure(host);
            lock (_hosts)
            {
                _hosts.Add(host);
            }

            return Task.FromResult<TestHost>(host);
        }

        public Task<TestHost> StartVsTestAsync(string testApplication, ControlPage page, System.Collections.Concurrent.ConcurrentDictionary<string, System.Text.Json.JsonElement> testCases, RunSettings? settings, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    [Theory]
    [InlineData(false, true, new[] { "mtp Shop.Tests.dll", "vstest Shop.Tests.dll", "vstest Shop.Tests.dll" })]
    [InlineData(true, true, new[] { "vstest Shop.Tests.dll", "vstest Shop.Tests.dll" })]
    public async Task The_platform_is_found_once_for_each_sandbox(bool isVsTest, bool fails, string[] starts)
    {
        var platforms = new FakePlatforms(Rule("a", 1)) { IsVsTest = isVsTest, HasVsTest = true, MtpFails = _ => fails };
        await using ArchitectureTestRunner runner = NewRunner(platforms);

        await runner.RunCoveragePassAsync(Token);
        await runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, Token);

        Assert.Equal(starts, platforms.Starts);
    }

    [Fact]
    public async Task A_host_that_does_not_start_fails_the_coverage_and_gives_the_sandbox_back()
    {
        var platforms = new FakePlatforms(Rule("a", 1)) { MtpFails = start => start == 1 };
        await using ArchitectureTestRunner runner = NewRunner(platforms, concurrency: 0);

        await Assert.ThrowsAsync<HostFailedException>(() => runner.RunCoveragePassAsync(Token));

        Assert.Single((await runner.RunCoveragePassAsync(Token).WaitAsync(TimeSpan.FromMinutes(1), Token)).Tests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_working_directory_goes_unless_it_is_kept(bool keep)
    {
        ArchitectureTestRunner runner = NewRunner(new FakePlatforms(Rule("a", 1)), keep: keep);
        await runner.RunCoveragePassAsync(Token);
        Assert.True(Directory.Exists(_output.Work));

        await runner.DisposeAsync();

        Assert.Equal(keep, Directory.Exists(_output.Work));
    }

    [Fact]
    public async Task A_disposed_runner_does_not_keep_anyone_waiting()
    {
        var release = new TaskCompletionSource();
        var platforms = new FakePlatforms(Rule("a", 1)) { Configure = h => h.BeforeRun = _ => release.Task };
        ArchitectureTestRunner runner = NewRunner(platforms);
        Task<CoverageResult> running = runner.RunCoveragePassAsync(Token);
        Task<MutantRunResult> waiting = runner.RunMutantAsync(1, ["a"], s_long, freshHost: false, Token);

        await runner.DisposeAsync();

        await Assert.ThrowsAsync<System.Threading.Channels.ChannelClosedException>(() => waiting.WaitAsync(TimeSpan.FromMinutes(1), Token));
        release.SetResult();
        await running;
    }

    [Fact]
    public async Task Nothing_comes_back_to_the_callers_context()
    {
        var context = new CallersContext();
        var platforms = new FakePlatforms(Rule("a", 1), Rule("b", 5)) { EndsLater = true };
        await using ArchitectureTestRunner runner = NewRunner(platforms, [new Variants("Shop.dll", [2, 1], symbols: true)], concurrency: 2);

        // Two at once, each with a sandbox of its own; the second one starts without the ids of its tests.
        CoverageResult coverage = await context.CheckAsync(() => runner.RunCoveragePassAsync(Token));
        MutantRunResult[] results = await context.CheckAsync(() => Task.WhenAll(
            runner.RunMutantAsync(0, ["a", "b"], s_long, freshHost: false, Token),
            runner.RunMutantAsync(1, ["a", "b"], s_long, freshHost: false, Token),
            runner.RunMutantAsync(2, ["a", "b"], s_long, freshHost: false, Token)));

        Assert.Multiple(
            () => coverage.Tests.Select(t => t.TestId).ShouldBe(["a", "b"]),
            () => results.Select(r => r.Status).ShouldBe([MutantStatus.Survived, MutantStatus.Killed, MutantStatus.Survived]));
    }

    [Fact]
    public async Task Nothing_of_a_vstest_host_comes_back_to_the_callers_context()
    {
        var context = new CallersContext();
        var platforms = new FakePlatforms(Rule("a", 1)) { EndsLater = true, IsVsTest = true };
        await using ArchitectureTestRunner runner = NewRunner(platforms);

        (await context.CheckAsync(() => runner.RunCoveragePassAsync(Token))).Tests.ShouldHaveSingleItem();
        platforms.Starts.ShouldBe(["vstest Shop.Tests.dll"]);
    }

    [Fact]
    public async Task Writing_again_does_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        int writes = 0;

        await context.CheckAsync(() => ArchitectureTestRunner.RetryAsync(() => ++writes < 3 ? Task.FromException(new IOException()) : CallersContext.Unfinished(true), () => CallersContext.Unfinished(true)));

        writes.ShouldBe(3);
    }
}

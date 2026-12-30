using MutateNet.Testing;
namespace MutateNet.Mtp.Tests;

public sealed class TestHostTests : IDisposable
{
    private static readonly TimeSpan s_long = TimeSpan.FromMinutes(5);
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-host-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private FakeHost NewHost(params FakeTest[] tests) =>
        new(ControlPage.Create(Path.Combine(_root, Guid.NewGuid().ToString("N")), 3), "Shop.Tests.dll", 7, tests);

    [Fact]
    public async Task A_run_returns_the_results_of_its_tests()
    {
        await using FakeHost host = NewHost(new FakeTest("a"), new FakeTest("b", Runs: _ => TestOutcome.Skipped));

        HostRunResult run = await host.RunAsync(["a", "b"], stopAtFirstFailure: true, s_long, Token);

        Assert.Equal([("a", TestOutcome.Passed), ("b", TestOutcome.Skipped)], run.Tests.OrderBy(t => t.Id, StringComparer.Ordinal).Select(t => (t.Id, t.Outcome)));
        Assert.False(run.StoppedEarly);
        Assert.True(run.Elapsed > TimeSpan.Zero);
        Assert.Equal(0, host.StopRequests);
        Assert.Equal([(0, "a,b", true)], host.Runs);
        Assert.Equal("Shop.Tests.dll", host.TestApplication);
        Assert.True(host.IsReusable);
        Assert.Empty(host.Unchecked);
    }

    [Fact]
    public async Task A_failure_stops_the_run_with_the_mutant_switched_off()
    {
        await using FakeHost host = NewHost(FakeTest.Kills("a", 2));
        host.Page.ActiveMutant = 2;

        HostRunResult run = await host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token);

        Assert.True(run.StoppedEarly);
        Assert.Equal(1, host.StopRequests);
        Assert.Equal(0, host.MutantWhenStopped);
        Assert.Equal(TestOutcome.Failed, Assert.Single(run.Tests).Outcome);
    }

    [Fact]
    public async Task A_failure_does_not_stop_a_run_that_wants_every_result()
    {
        await using FakeHost host = NewHost(new FakeTest("a", Runs: _ => TestOutcome.Failed), new FakeTest("b"));

        HostRunResult run = await host.RunAsync(["a", "b"], stopAtFirstFailure: false, s_long, Token);

        Assert.False(run.StoppedEarly);
        Assert.Equal(2, run.Tests.Count);
        Assert.Equal(0, host.StopRequests);
        Assert.Equal([(0, "a,b", false)], host.Runs);
    }

    [Fact]
    public async Task A_run_that_does_not_end_is_a_timeout_and_the_host_is_killed()
    {
        await using FakeHost host = NewHost(new FakeTest("a"));
        host.BeforeRun = _ => Task.Delay(Timeout.Infinite, Token);

        HostTimeoutException ex = await Assert.ThrowsAsync<HostTimeoutException>(() => host.RunAsync(["a"], stopAtFirstFailure: true, TimeSpan.FromMilliseconds(20), Token));

        Assert.Equal(TimeSpan.FromMilliseconds(20), ex.Timeout);
        Assert.Equal("The test run did not finish within 20 ms.", ex.Message);
        Assert.True(host.Killed);
    }

    [Fact]
    public async Task A_run_whose_tests_still_finish_gets_more_time()
    {
        // A result every 300 ms, and an end long after the limit, so that a timer that is late on a busy machine still fires before it.
        await using FakeHost host = NewHost([.. "abcde".Select(c => new FakeTest(c.ToString()))]);
        host.AfterEachTest = _ => Task.Delay(300, Token);

        HostRunResult run = await host.RunAsync(["a", "b", "c", "d", "e"], stopAtFirstFailure: true, TimeSpan.FromMilliseconds(800), Token);

        Assert.Equal(5, run.Tests.Count);
        Assert.False(host.Killed);
    }

    [Fact]
    public async Task A_run_that_is_given_up_leaves_the_host_ready_for_the_next()
    {
        using var cancel = new CancellationTokenSource();
        await using FakeHost host = NewHost(new FakeTest("a"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            host.BeforeRun = async h =>
            {
                await cancel.CancelAsync();
                await Task.Delay(Timeout.Infinite, Token);
            };
            await host.RunAsync(["a"], stopAtFirstFailure: true, s_long, cancel.Token);
        });
        Assert.False(host.Killed);
        host.BeforeRun = _ => Task.CompletedTask;

        Assert.Single((await host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token).WaitAsync(TimeSpan.FromSeconds(30), Token)).Tests);
    }

    [Fact]
    public async Task A_run_that_stops_finishing_tests_is_a_timeout_after_the_extra_time()
    {
        // The second result comes well after the start, so there is extra time when the limit is reached.
        await using FakeHost host = NewHost(new FakeTest("a"), new FakeTest("b"));
        host.AfterEachTest = h => h.State.Add("first") ? Task.Delay(600, Token) : new TaskCompletionSource().Task;

        await Assert.ThrowsAsync<HostTimeoutException>(() => host.RunAsync(["a", "b"], stopAtFirstFailure: true, TimeSpan.FromMilliseconds(1000), Token).WaitAsync(TimeSpan.FromSeconds(30), Token));

        Assert.True(host.Killed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Giving_up_is_no_timeout_even_when_the_host_goes_on(bool afterAResult)
    {
        using var cancel = new CancellationTokenSource();
        var never = new TaskCompletionSource();
        await using FakeHost host = NewHost(new FakeTest("a"));
        host.IgnoresCancellation = true;
        async Task GiveUpAsync(FakeHost _)
        {
            await cancel.CancelAsync();
            await never.Task;
        }

        if (afterAResult)
        {
            host.AfterEachTest = GiveUpAsync;
        }
        else
        {
            host.BeforeRun = GiveUpAsync;
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.RunAsync(["a"], stopAtFirstFailure: true, s_long, cancel.Token).WaitAsync(TimeSpan.FromSeconds(30), Token));

        Assert.False(host.Killed);
    }

    [Fact]
    public async Task A_host_failure_reaches_the_caller()
    {
        await using FakeHost host = NewHost(new FakeTest("a"));
        host.BeforeRun = _ => throw new HostFailedException("gone");

        Assert.Equal("gone", (await Assert.ThrowsAsync<HostFailedException>(() => host.RunAsync(["a"], stopAtFirstFailure: false, s_long, Token))).Message);
        Assert.Equal("testIds", (await Assert.ThrowsAsync<ArgumentNullException>(() => host.RunAsync(null!, stopAtFirstFailure: false, s_long, Token))).ParamName);
    }

    [Fact]
    public async Task Runs_are_served_one_at_a_time()
    {
        var release = new TaskCompletionSource();
        await using FakeHost host = NewHost(new FakeTest("a"), new FakeTest("b"));
        host.BeforeRun = _ => release.Task;

        Task<HostRunResult> first = host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token);
        Task<HostRunResult> second = host.RunAsync(["b"], stopAtFirstFailure: true, s_long, Token);
        Assert.Single(host.Runs);
        release.SetResult();

        Assert.Equal("a", Assert.Single((await first).Tests).Id);
        Assert.Equal("b", Assert.Single((await second).Tests).Id);
        Assert.Equal(["a", "b"], host.Runs.Select(r => r.Tests));
    }

    [Theory]
    // No result yet: stuck.
    [InlineData(100, 0, 100, 0)]
    [InlineData(110, 0, 100, -10)]
    // The limit starts again with the last result.
    [InlineData(100, 60, 100, 60)]
    [InlineData(150, 60, 100, 10)]
    [InlineData(160, 60, 100, 0)]
    [InlineData(170, 60, 100, -10)]
    // Up to three times the limit in all.
    [InlineData(260, 199, 100, 39)]
    [InlineData(260, 200, 100, 40)]
    [InlineData(260, 250, 100, 40)]
    [InlineData(300, 290, 100, 0)]
    [InlineData(320, 310, 100, -20)]
    public void A_slow_run_gets_the_limit_again_from_its_last_result(int elapsed, int lastResult, int timeout, int extra)
    {
        Assert.Equal(TimeSpan.FromMilliseconds(extra), TestHost.ExtraTime(TimeSpan.FromMilliseconds(elapsed), TimeSpan.FromMilliseconds(lastResult), TimeSpan.FromMilliseconds(timeout)));
    }

    [Fact]
    public async Task A_run_does_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        await using FakeHost host = NewHost(new FakeTest("a"), FakeTest.Kills("b", 0));
        // A run that ends at once: what is awaited after it is the first to take time.
        await context.CheckAsync(() => host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token));
        host.EndsLater = true;

        (await context.CheckAsync(() => host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token))).StoppedEarly.ShouldBeFalse();
        (await context.CheckAsync(() => host.RunAsync(["a", "b"], stopAtFirstFailure: true, s_long, Token))).StoppedEarly.ShouldBeTrue();
        (await context.CheckAsync(() => host.RunAsync(["a"], stopAtFirstFailure: true, s_long, new TestHost.LoopWatch(TimeSpan.FromMinutes(1), [0, 9, 9, 9]), Token))).StoppedEarly.ShouldBeFalse();
        (await context.CheckAsync(() => host.RunAsync(["b"], stopAtFirstFailure: true, s_long, new TestHost.LoopWatch(TimeSpan.FromMinutes(1), [0, 9, 9, 9]), Token))).StoppedEarly.ShouldBeTrue();
    }

    [Fact]
    public async Task Runs_that_wait_for_each_other_do_not_come_back_to_the_callers_context()
    {
        await using FakeHost host = NewHost(new FakeTest("a"));
        host.BeforeRun = _ => Task.Delay(50, Token);

        HostRunResult[] runs = await new CallersContext().CheckAsync(() => Task.WhenAll(
            host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token),
            host.RunAsync(["a"], stopAtFirstFailure: true, s_long, Token)));

        Assert.All(runs, r => r.Tests.ShouldHaveSingleItem());
    }

    [Fact]
    public async Task A_timeout_does_not_come_back_to_the_callers_context()
    {
        var context = new CallersContext();
        await using FakeHost host = NewHost(new FakeTest("a"));
        host.BeforeRun = _ => Task.Delay(Timeout.Infinite, Token);
        host.DisposesLater = true;

        await context.ThrowsAsync<HostTimeoutException>(() => host.RunAsync(["a"], stopAtFirstFailure: true, TimeSpan.FromMilliseconds(50), Token));

        host.Killed.ShouldBeTrue();
    }

    [Fact]
    public async Task A_run_that_ends_in_time_is_not_watched_for_a_loop()
    {
        await using FakeHost host = NewHost(new FakeTest("a"));
        host.BeforeRun = _ => Task.Delay(200, Token);

        (await host.RunAsync(["a"], stopAtFirstFailure: true, s_long, new TestHost.LoopWatch(s_long, [1, 1, 1, 1]), Token)).Tests.ShouldHaveSingleItem();

        host.Captures.ShouldBeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    public async Task A_run_whose_limit_comes_before_the_watch_is_not_watched(int more)
    {
        FakeHost host = NewHost(new FakeTest("a"));
        host.BeforeRun = _ => Task.Delay(Timeout.Infinite, Token);
        TimeSpan limit = TimeSpan.FromMilliseconds(200);

        await Should.ThrowAsync<HostTimeoutException>(() => host.RunAsync(["a"], stopAtFirstFailure: true, limit, new TestHost.LoopWatch(limit + TimeSpan.FromSeconds(more), [1, 1, 1, 1]), Token));

        host.Killed.ShouldBeTrue();
    }

    /// <summary>A second look at an endless loop: its hits go up until the next one is past the limit.</summary>
    [Theory]
    [InlineData(200, true)]
    [InlineData(60_000, false)]
    public async Task A_loop_that_goes_on_past_a_tenth_of_its_limit_is_ended_when_patience_runs_out(int patience, bool ends)
    {
        await using FakeHost host = NewHost(new FakeTest("a"));
        host.Page.Activate(1, 1_000_000);
        int limit = 0;
        host.BeforeRun = async _ =>
        {
            SetHits(host.Page, 100_001);
            for (int i = 0; i < 40 && (limit = host.Page.HitLimit) != 1; i++)
            {
                await Task.Delay(25, Token);
            }
        };

        await Should.NotThrowAsync(() => host.RunAsync(["a"], stopAtFirstFailure: true, s_long, new TestHost.LoopWatch(s_long, [1, 1, 1, 1]) { Patience = TimeSpan.FromMilliseconds(patience) }, Token));

        limit.ShouldBe(ends ? 1 : 1_000_000);
    }

    [Theory]
    [InlineData(100_000, 1_000_000)]
    [InlineData(5, 0)]
    public async Task A_mutant_short_of_a_tenth_of_its_limit_or_without_one_runs_on(int hits, int hitLimit)
    {
        await using FakeHost host = NewHost(new FakeTest("a"));
        host.Page.Activate(1, hitLimit);
        host.BeforeRun = async _ =>
        {
            SetHits(host.Page, hits);
            await Task.Delay(300, Token);
        };

        await Should.NotThrowAsync(() => host.RunAsync(["a"], stopAtFirstFailure: true, s_long, new TestHost.LoopWatch(s_long, [1, 1, 1, 1]) { Patience = TimeSpan.FromMilliseconds(1) }, Token));

        host.Page.HitLimit.ShouldBe(hitLimit);
    }

    /// <summary>What the mutated code does: the count of the active mutant is the sixth number of the page.</summary>
    private static void SetHits(ControlPage page, int hits)
    {
        using var file = new FileStream(page.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        file.Position = 5 * sizeof(int);
        file.Write(BitConverter.GetBytes(hits));
    }

    [Fact]
    public async Task A_host_that_cannot_stop_after_a_failure_fails_the_run()
    {
        await using FakeHost host = NewHost(new FakeTest("a", Runs: _ => TestOutcome.Failed));
        host.StopsAfter = _ => throw new HostFailedException("gone");

        (await Should.ThrowAsync<HostFailedException>(() => host.RunAsync(["a"], stopAtFirstFailure: true, s_long, new TestHost.LoopWatch(s_long, [1, 1, 1, 1]), Token))).Message.ShouldBe("gone");
    }

    [Fact]
    public async Task Tests_that_stop_soon_after_a_failure_are_not_watched()
    {
        await using FakeHost host = NewHost(new FakeTest("a", Runs: _ => TestOutcome.Failed));
        host.StopsAfter = _ => Task.Delay(20, Token);
        host.StopsSoon = s_long;

        (await host.RunAsync(["a"], stopAtFirstFailure: true, s_long, new TestHost.LoopWatch(s_long, [1, 1, 1, 1]), Token)).StoppedEarly.ShouldBeTrue();

        host.Captures.ShouldBeFalse();
    }
}

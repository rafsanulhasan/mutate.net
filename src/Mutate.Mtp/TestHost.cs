using MutateNet.Core;
using System.Diagnostics;

namespace MutateNet.Mtp;

/// <summary>
/// One warm test process with its own control page, whatever test platform it speaks: <see cref="MtpHost"/> for
/// Microsoft.Testing.Platform, <see cref="VsTestHost"/> for VSTest. Requests are served one at a time; the process
/// stays up between them, so switching mutants costs a write to the page.
/// </summary>
public abstract class TestHost : IAsyncDisposable
{
    private volatile HostRun? _run;

    private protected TestHost(ControlPage page, string testApplication)
    {
        Page = page;
        TestApplication = testApplication;
    }

    /// <summary>The control page the host's mutated assembly maps.</summary>
    public ControlPage Page { get; }

    /// <summary>The test application this host runs.</summary>
    public string TestApplication { get; }

    /// <summary>Limits each request to the classes of its tests; null when the test framework cannot do that.</summary>
    internal XunitClassSelection? Classes { get; set; }

    /// <summary>Has NUnit look only for the tests of a request; null when the test framework is another.</summary>
    internal NUnitSelection? NUnit { get; set; }

    /// <summary>The host's process id, also after it has ended.</summary>
    public abstract int ProcessId { get; }

    /// <summary>Whether a mutant ran in this process before. Something of it, such as a thread, can still be there.</summary>
    public bool RanMutant { get; set; }

    /// <summary>
    /// Mutants judged in this host since its killing tests last passed without a mutant, with the test that killed each
    /// one (null for a survivor).
    /// </summary>
    internal List<(int MutantId, string? KillingTestId)> Unchecked { get; } = [];

    /// <summary>
    /// False once a stopped run did not end in time (see <see cref="StopGrace"/>) or took the host down: its tests may
    /// still be running, so the host must be replaced instead of taking another run.
    /// </summary>
    public bool IsReusable { get; protected set; } = true;

    /// <summary>
    /// How long a run stopped at its first failure may take to end before the host is given up. The tests that were
    /// already running have to finish; replacing the host costs about as much as this.
    /// </summary>
    internal static readonly TimeSpan StopGrace = TimeSpan.FromSeconds(2);

    /// <summary>When a stopped run should have ended, unless a test of it is stuck.</summary>
    internal TimeSpan StopsSoon { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Held by the request being served. Never disposed: a run that killed the host still releases it on the way out.</summary>
    private protected SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>The run being served, to which results belong, or the one before; null before the first.</summary>
    private protected HostRun? CurrentRun => _run;

    /// <summary>Discovers every test.</summary>
    public abstract Task<IReadOnlyList<DiscoveredTest>> DiscoverAsync(CancellationToken cancellationToken);

    /// <summary>The memory the host has now, in bytes; 0 when it has ended.</summary>
    internal virtual long Memory => HostMemory.Of(ProcessId);

    /// <summary>The most memory the host had so far, in bytes; 0 when it has ended.</summary>
    internal virtual long PeakMemory => HostMemory.PeakOf(ProcessId);

    /// <summary>For a host that is gone: true when its code called itself until the stack was full.</summary>
    internal abstract Task<bool> StackOverflowedAsync();

    /// <summary>Kills the host process. The host cannot be used afterwards.</summary>
    public abstract Task KillAsync();

    /// <inheritdoc />
    public abstract ValueTask DisposeAsync();

    /// <summary>Sends a run request. The task ends when the host says the run has, or with a <see cref="HostFailedException"/>.</summary>
    /// <param name="run">Takes the results.</param>
    /// <param name="testIds">The tests to run.</param>
    /// <param name="stopAtFirstFailure">The rest of the tests does not matter once one has failed.</param>
    /// <param name="cancellationToken">Gives the run up.</param>
    private protected abstract Task SendRunAsync(HostRun run, IReadOnlyCollection<string> testIds, bool stopAtFirstFailure, CancellationToken cancellationToken);

    /// <summary>
    /// Ends a run whose verdict is known and waits for it to end, at most <see cref="StopGrace"/>. Sets
    /// <see cref="IsReusable"/> to false when it does not.
    /// </summary>
    private protected abstract Task StopRunAsync(Task run, CancellationToken cancellationToken);

    /// <summary>
    /// Runs the given tests. With <paramref name="stopAtFirstFailure"/>, the active mutant is switched off and the
    /// request cancelled as soon as a test fails, and the call returns once the host has really stopped: a host serves
    /// one request at a time, and tests left over from this run would mix with the next one. When <paramref name="timeout"/> passes first, the host is killed and
    /// <see cref="HostTimeoutException"/> is thrown: a mutant that loops forever ignores cancellation.
    /// </summary>
    public Task<HostRunResult> RunAsync(IReadOnlyCollection<string> testIds, bool stopAtFirstFailure, TimeSpan timeout, CancellationToken cancellationToken) =>
        RunAsync(testIds, stopAtFirstFailure, timeout, loopWatch: null, cancellationToken);

    /// <summary>As above; a run that is still going when <paramref name="loopWatch"/> says so is watched for an endless loop.</summary>
    internal async Task<HostRunResult> RunAsync(IReadOnlyCollection<string> testIds, bool stopAtFirstFailure, TimeSpan timeout, LoopWatch? loopWatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        await OffContext.Leave();
        await Gate.WaitAsync(cancellationToken);
        var watch = Stopwatch.StartNew();
        var current = new HostRun(testIds, watch);
        Task failed = stopAtFirstFailure ? current.Failed : new TaskCompletionSource().Task;
        _run = current;
        try
        {
            Task run = SendRunAsync(current, testIds, stopAtFirstFailure, cancellationToken);
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task limit = Task.Delay(timeout, timer.Token);
            Task finished;
            // Full of memory is the end at once: more time would only take more of it.
            Task full = loopWatch is { Memory: > 0 and var most } ? FillsMemoryAsync(most, timer.Token) : new TaskCompletionSource().Task;
            Task lostPatience = loopWatch is { Patience: { Ticks: > 0 } patience } ? EndLoopAsync(patience, Task.WhenAny(run, failed, limit, full)) : Task.CompletedTask;
            if (loopWatch is { } loops)
            {
                Task late = Task.Delay(loops.After, timer.Token);
                if (await Task.WhenAny(run, failed, limit, full, late) == late)
                {
                    Page.StartWatching(loops.HitLimits);
                }
            }

            finished = await Task.WhenAny(run, failed, limit, full);
            while (finished == limit && limit.IsCompletedSuccessfully && ExtraTime(watch.Elapsed, current.LastResult, timeout) is { Ticks: > 0 } extra)
            {
                limit = Task.Delay(extra, timer.Token);
                finished = await Task.WhenAny(run, failed, limit, full);
            }

            await timer.CancelAsync();
            await lostPatience;
            if (finished == limit || finished == full)
            {
                cancellationToken.ThrowIfCancellationRequested();
                HitLimitCause stop = finished == full ? HitLimitCause.Memory : Page.StopReason; // not known once the host is gone
                await KillAsync();
                throw new HostTimeoutException(timeout) { StopReason = stop, Elapsed = finished == full ? watch.Elapsed : timeout };
            }

            // Every result of a run arrives before its end.
            bool stopped = failed.IsCompleted;
            TimeSpan elapsed = watch.Elapsed;
            HitLimitCause stopReason = Page.StopReason;
            if (stopped)
            {
                // Off first, so tests that are still running don't loop in the mutant or reach its hit limit.
                Page.ActiveMutant = 0;
                Task stop = StopRunAsync(run, cancellationToken);
                if (loopWatch is { } left)
                {
                    await stop.WaitAsync(StopsSoon, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    if (!stop.IsCompleted)
                    {
                        // A test that ran beside the failed one can be in a loop that the mutant made endless and that goes on without it.
                        Page.StartWatching(left.HitLimits);
                    }
                }

                await stop;
            }
            else
            {
                await run;
            }

            return new HostRunResult(current.Results, stopped, elapsed) { StopReason = stopReason };
        }
        catch (OperationCanceledException)
        {
            // Its tests go on, with the mutant active.
            IsReusable = false;
            throw;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>When to look for an endless loop that does not hold the active mutant, and how many hits make one.</summary>
    /// <param name="After">How long the run may take before.</param>
    /// <param name="HitLimits">How often each mutant's code may run after that, by mutant id.</param>
    internal readonly record struct LoopWatch(TimeSpan After, IReadOnlyList<int> HitLimits)
    {
        /// <summary>
        /// For a second look: how long the active mutant's code may still run once it has run a tenth of its raised hit limit, which is
        /// more than stopped it the first time. Zero: until the limit.
        /// </summary>
        public TimeSpan Patience { get; init; }

        /// <summary>How many bytes of memory the host may take; 0: any.</summary>
        public long Memory { get; init; }
    }

    private static readonly TimeSpan s_betweenLooks = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan s_firstLook = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Has the mutant's code stop itself when it goes on for longer than <paramref name="patience"/>. The host then stays warm; at the time
    /// limit it would have to go.
    /// </summary>
    private async Task EndLoopAsync(TimeSpan patience, Task ended)
    {
        int enough = Page.HitLimit / 10;
        while (enough > 0 && !await EndsWithinAsync(s_betweenLooks))
        {
            if (Page.ActiveHits > enough)
            {
                if (!await EndsWithinAsync(patience))
                {
                    Page.EndLoop();
                }

                return;
            }
        }

        async Task<bool> EndsWithinAsync(TimeSpan time)
        {
            await ended.WaitAsync(time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return ended.IsCompleted;
        }
    }

    /// <summary>
    /// Ends when the host takes more than <paramref name="most"/> bytes, and never when it does not. Most runs are over before it looks for
    /// the first time.
    /// </summary>
    private async Task FillsMemoryAsync(long most, CancellationToken ended)
    {
        await Task.Delay(s_firstLook, ended).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        while (!ended.IsCancellationRequested && Memory <= most)
        {
            await Task.Delay(s_betweenLooks, ended).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        if (ended.IsCancellationRequested)
        {
            await Task.Delay(Timeout.Infinite, ended).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// How much longer a run at its time limit may go on; zero or less when it is over. A run whose tests still finish is slow
    /// (a busy machine), not stuck, so it gets the limit again from its last result, up to three times the limit in all.
    /// </summary>
    internal static TimeSpan ExtraTime(TimeSpan elapsed, TimeSpan lastResult, TimeSpan timeout)
    {
        long end = Math.Min((lastResult + timeout).Ticks, (3 * timeout).Ticks);
        return TimeSpan.FromTicks(end) - elapsed;
    }

    /// <summary>Kills a process and its children, if it is still there.</summary>
    private protected static void KillProcess(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }
    }
}

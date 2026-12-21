using System.Threading.Channels;
using MutateNet.Core;

namespace MutateNet.Mtp;

/// <summary>Settings for <see cref="MtpTestRunner"/>.</summary>
public sealed class MtpTestRunnerOptions
{
    /// <summary>The built test application (the test project's output .dll), outside the sandbox.</summary>
    public required string TestApplicationPath { get; init; }

    /// <summary>The mutated assembly to put in place of the original in the sandbox.</summary>
    public required string MutatedAssemblyPath { get; init; }

    /// <summary>The number of mutants in the mutated assembly (the highest id).</summary>
    public required int MutantCount { get; init; }

    /// <summary>A directory the runner may delete and fill: the sandbox copy and the control pages go here.</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>How many warm hosts run mutants at once.</summary>
    public int Concurrency { get; init; } = Math.Max(1, Environment.ProcessorCount / 2);

    /// <summary>Computes a fingerprint of a test's source for the result cache; null leaves tests without one.</summary>
    public Func<DiscoveredTest, string?>? Fingerprint { get; init; }

    /// <summary>The limit for discovery and for each test of the coverage pass.</summary>
    public TimeSpan CoverageTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Leaves <see cref="WorkingDirectory"/> in place on dispose instead of deleting it, to look into a run.</summary>
    public bool KeepWorkingDirectory { get; init; }
}

/// <summary>
/// Runs a Microsoft.Testing.Platform test project against a mutated assembly. The test output is copied to a
/// sandbox once (its assemblies hard-linked where possible), with the mutated assembly in place of the original;
/// every host runs from that copy with its own control page. Hosts stay warm across mutants and are replaced only
/// after a timeout or a crash. Disposing the runner stops the hosts and deletes the working directory.
/// </summary>
public sealed class MtpTestRunner : ITestRunner
{
    private readonly MtpTestRunnerOptions _options;
    private readonly Channel<MtpHost> _idle = Channel.CreateUnbounded<MtpHost>();
    private readonly List<MtpHost> _all = [];
    private readonly Lock _lock = new();
    private string? _sandboxApplication;
    private int _nextPage;
    private int _starting;

    /// <summary>Creates a runner. Nothing starts until the first call.</summary>
    public MtpTestRunner(MtpTestRunnerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <summary>The tests found by the coverage pass, by id.</summary>
    public IReadOnlyDictionary<string, DiscoveredTest> Tests { get; private set; } = new Dictionary<string, DiscoveredTest>();

    /// <summary>Hosts started so far, replacements included.</summary>
    public int HostsStarted => _nextPage;

    /// <summary>How the sandbox was filled, once the first host has started.</summary>
    public SandboxStats? Sandbox { get; private set; }

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        MtpHost host = await RentAsync(cancellationToken).ConfigureAwait(false);
        bool keep = true;
        try
        {
            host.Page.ActiveMutant = 0;
            host.Page.StartCoverage();
            IReadOnlyList<DiscoveredTest> tests = await host.DiscoverAsync(cancellationToken).ConfigureAwait(false);
            int[] staticHits = host.Page.StopCoverage();
            int[] staticCounts = Counts(host.Page, staticHits);
            Tests = tests.ToDictionary(t => t.Id, StringComparer.Ordinal);

            var coverage = new List<TestCoverage>(tests.Count);
            foreach (DiscoveredTest test in tests)
            {
                host.Page.StartCoverage();
                HostRunResult run = await host.RunAsync([test.Id], stopAtFirstFailure: false, _options.CoverageTimeout, cancellationToken).ConfigureAwait(false);
                int[] hits = host.Page.StopCoverage();
                TestResult? result = run.Tests.FirstOrDefault(r => r.Id == test.Id);
                bool passed = result is { Outcome: TestOutcome.Passed or TestOutcome.Skipped };
                TimeSpan duration = result is { Duration.Ticks: > 0 } ? result.Duration : run.Elapsed;
                coverage.Add(new TestCoverage(test.Id, test.DisplayName, passed, duration, hits, _options.Fingerprint?.Invoke(test), test.FilePath, Counts(host.Page, hits)));
            }

            return new CoverageResult(coverage, staticHits, staticCounts);
        }
        catch (HostTimeoutException)
        {
            keep = false;
            throw;
        }
        finally
        {
            await ReturnAsync(host, keep).ConfigureAwait(false);
        }
    }

    /// <summary>Runs the given tests with one mutant active in a warm host and stops at the first failure.</summary>
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost: false, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// Past the hit limit the runtime throws in the mutated code, which fails the test and stops the run; the page
    /// says why, so the mutant is a timeout, not a kill. The host stays warm: only the test's own call stack unwound.
    /// </remarks>
    public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        // A fresh host still takes a pool slot, so at most Concurrency test processes run at once.
        MtpHost pooled = await RentAsync(cancellationToken).ConfigureAwait(false);
        MtpHost host = pooled;
        bool keep = true;
        try
        {
            if (freshHost)
            {
                try
                {
                    host = await StartHostAsync(reserved: false, track: false, activeMutant: mutantId, hitLimit, cancellationToken).ConfigureAwait(false);
                }
                catch (HostFailedException)
                {
                    // Static code runs when a test first touches its type, not at start-up, so this is not the mutant.
                    return new MutantRunResult(MutantStatus.RuntimeError, null, TimeSpan.Zero);
                }
            }
            else
            {
                host.Page.Activate(mutantId, hitLimit);
            }

            HostRunResult run = await host.RunAsync(testIds, stopAtFirstFailure: true, timeout, cancellationToken).ConfigureAwait(false);
            host.Page.ActiveMutant = 0;
            if (host.Page.HitLimitReached)
            {
                return new MutantRunResult(MutantStatus.Timeout, null, run.Elapsed, MutantRunResult.HitLimitReason(hitLimit));
            }

            if (run.FirstFailure is { } failure)
            {
                return new MutantRunResult(MutantStatus.Killed, failure.Id, run.Elapsed);
            }

            return run.Tests.Count == 0
                ? new MutantRunResult(MutantStatus.RuntimeError, null, run.Elapsed)
                : new MutantRunResult(MutantStatus.Survived, null, run.Elapsed);
        }
        catch (HostTimeoutException)
        {
            keep = freshHost;
            return new MutantRunResult(MutantStatus.Timeout, null, timeout);
        }
        catch (HostFailedException)
        {
            keep = freshHost;
            // The exception the hit limit threw can take the host down (on a thread of the code's own, say).
            return host.Page.HitLimitReached
                ? new MutantRunResult(MutantStatus.Timeout, null, TimeSpan.Zero, MutantRunResult.HitLimitReason(hitLimit))
                : new MutantRunResult(MutantStatus.RuntimeError, null, TimeSpan.Zero);
        }
        finally
        {
            if (!ReferenceEquals(host, pooled))
            {
                await host.DisposeAsync().ConfigureAwait(false);
            }

            await ReturnAsync(pooled, keep).ConfigureAwait(false);
        }
    }

    /// <summary>Starts hosts until <see cref="MtpTestRunnerOptions.Concurrency"/> are running, so the first mutants don't wait for start-up.</summary>
    public async Task WarmUpAsync(CancellationToken cancellationToken)
    {
        int missing;
        lock (_lock)
        {
            missing = Math.Max(0, _options.Concurrency - _all.Count - _starting);
            _starting += missing;
        }

        MtpHost[] started = await Task.WhenAll(Enumerable.Range(0, missing).Select(_ => StartHostAsync(reserved: true, cancellationToken))).ConfigureAwait(false);
        foreach (MtpHost host in started)
        {
            _idle.Writer.TryWrite(host);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        MtpHost[] hosts;
        lock (_lock)
        {
            hosts = [.. _all];
            _all.Clear();
        }

        _idle.Writer.TryComplete();
        await Task.WhenAll(hosts.Select(h => h.DisposeAsync().AsTask())).ConfigureAwait(false);

        // The sandbox and control pages are only for this run; left behind, each run's copy piles up.
        if (!_options.KeepWorkingDirectory)
        {
            TestSandbox.TryDeleteDirectory(_options.WorkingDirectory);
        }
    }

    private async Task<MtpHost> RentAsync(CancellationToken cancellationToken)
    {
        if (_idle.Reader.TryRead(out MtpHost? idle))
        {
            return idle;
        }

        bool start;
        lock (_lock)
        {
            start = _all.Count + _starting < _options.Concurrency;
            if (start)
            {
                _starting++;
            }
        }

        return start
            ? await StartHostAsync(reserved: true, cancellationToken).ConfigureAwait(false)
            : await _idle.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ReturnAsync(MtpHost host, bool keep)
    {
        if (keep)
        {
            _idle.Writer.TryWrite(host);
            return;
        }

        lock (_lock)
        {
            _all.Remove(host);
        }

        await host.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>How many times each of <paramref name="ids"/> was reached, read from the page after the capture stopped.</summary>
    private static int[] Counts(ControlPage page, int[] ids)
    {
        int[] counts = page.ReadHitCounts();
        return [.. ids.Select(id => counts[id])];
    }

    private async Task<MtpHost> StartHostAsync(bool reserved, CancellationToken cancellationToken) =>
        await StartHostAsync(reserved, track: true, activeMutant: 0, hitLimit: 0, cancellationToken).ConfigureAwait(false);

    private async Task<MtpHost> StartHostAsync(bool reserved, bool track, int activeMutant, int hitLimit, CancellationToken cancellationToken)
    {
        try
        {
            string application = PrepareSandbox();
            int number = Interlocked.Increment(ref _nextPage);
            ControlPage page = ControlPage.Create(Path.Combine(_options.WorkingDirectory, "control", $"host-{number}.ctl"), _options.MutantCount);
            // Set before the process starts, so static initialization already sees the mutant.
            page.Activate(activeMutant, hitLimit);
            MtpHost host = await MtpHost.StartAsync(application, page, cancellationToken).ConfigureAwait(false);
            if (track)
            {
                lock (_lock)
                {
                    _all.Add(host);
                }
            }

            return host;
        }
        finally
        {
            if (reserved)
            {
                lock (_lock)
                {
                    _starting--;
                }
            }
        }
    }

    private string PrepareSandbox()
    {
        lock (_lock)
        {
            if (_sandboxApplication is not null)
            {
                return _sandboxApplication;
            }

            _sandboxApplication = TestSandbox.Create(_options.TestApplicationPath, _options.MutatedAssemblyPath, _options.WorkingDirectory, out SandboxStats stats);
            Sandbox = stats;
            Directory.CreateDirectory(Path.Combine(_options.WorkingDirectory, "control"));
            return _sandboxApplication;
        }
    }
}

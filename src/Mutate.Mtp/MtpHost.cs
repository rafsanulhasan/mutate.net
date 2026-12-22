using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Testing.Platform.ServerMode.Client;
using MutateNet.Core;

namespace MutateNet.Mtp;

/// <summary>A test discovered in a host.</summary>
/// <param name="Id">The test node uid, used to run the test on its own.</param>
/// <param name="DisplayName">The name shown in reports.</param>
/// <param name="FilePath">The test's source file, when the framework reports it.</param>
/// <param name="LineStart">The first line of the test, when reported.</param>
/// <param name="LineEnd">The last line of the test, when reported.</param>
/// <param name="ClassName">The test's fully qualified class, when the framework reports it.</param>
/// <param name="MethodName">The test's method, without parameters, when the framework reports it.</param>
/// <param name="Traits">The test's traits and categories (MTP's test metadata), as key and value.</param>
public sealed record DiscoveredTest(
    string Id,
    string DisplayName,
    string? FilePath = null,
    int? LineStart = null,
    int? LineEnd = null,
    string? ClassName = null,
    string? MethodName = null,
    IReadOnlyList<KeyValuePair<string, string>>? Traits = null)
{
    /// <summary>Class and method, as <c>dotnet test --filter FullyQualifiedName</c> sees it; the display name when the framework reports no method.</summary>
    public string FullyQualifiedName => ClassName is { } type && MethodName is { } method ? $"{type}.{method}" : DisplayName;

    /// <summary>What a <see cref="TestFilter"/> sees of the test.</summary>
    public TestInfo ToTestInfo() => new(FullyQualifiedName, DisplayName, Traits ?? [], ClassName, MethodName);

    /// <summary>Reads a test from a discovery update's node properties.</summary>
    internal static DiscoveredTest FromNode(string uid, MtpTestNodeUpdate node)
    {
        IReadOnlyDictionary<string, object?> properties = node.Node;
        string? type = properties.TryGetValue("location.type", out object? t) ? t as string : null;
        string? method = properties.TryGetValue("location.method", out object? m) ? m as string : null;
        if (method is not null && method.IndexOf('(', StringComparison.Ordinal) is int paren and > 0)
        {
            method = method[..paren];
        }

        return new DiscoveredTest(uid, node.DisplayName ?? uid, node.FilePath, node.LineStart, node.LineEnd, type, method, ReadTraits(properties));
    }

    // On the wire: "traits": [ { "Category": "Fast" }, { "Owner": "me" } ].
    private static List<KeyValuePair<string, string>>? ReadTraits(IReadOnlyDictionary<string, object?> properties)
    {
        if (!properties.TryGetValue("traits", out object? value) || value is not System.Collections.IEnumerable items || value is string)
        {
            return null;
        }

        var traits = new List<KeyValuePair<string, string>>();
        foreach (object? item in items)
        {
            switch (item)
            {
                case IDictionary<string, object?> pairs:
                    traits.AddRange(pairs.Select(p => new KeyValuePair<string, string>(p.Key, p.Value?.ToString() ?? "")));
                    break;
                case KeyValuePair<string, string> pair:
                    traits.Add(pair);
                    break;
            }
        }

        return traits;
    }
}

/// <summary>The final state of one test in a run.</summary>
/// <param name="Id">The test node uid.</param>
/// <param name="Outcome">How the test ended.</param>
/// <param name="Duration">The duration the test framework reported, or zero.</param>
/// <param name="Message">The failure message, when there is one.</param>
public sealed record TestResult(string Id, TestOutcome Outcome, TimeSpan Duration, string? Message);

/// <summary>How a test ended.</summary>
public enum TestOutcome
{
    /// <summary>The test passed.</summary>
    Passed,

    /// <summary>The test failed or errored.</summary>
    Failed,

    /// <summary>The test was skipped.</summary>
    Skipped,

    /// <summary>The run stopped before the test finished.</summary>
    Cancelled,
}

/// <summary>The result of one run request.</summary>
/// <param name="Tests">The tests that reported a final state.</param>
/// <param name="StoppedEarly">True when the run was stopped at the first failure.</param>
/// <param name="Elapsed">Wall-clock time of the request.</param>
public sealed record HostRunResult(IReadOnlyList<TestResult> Tests, bool StoppedEarly, TimeSpan Elapsed)
{
    /// <summary>The first failed test, if any.</summary>
    public TestResult? FirstFailure => Tests.FirstOrDefault(t => t.Outcome == TestOutcome.Failed);
}

/// <summary>Thrown when a run exceeds its time limit. The host has been killed and must be replaced.</summary>
public sealed class HostTimeoutException(TimeSpan timeout) : Exception($"The test run did not finish within {timeout.TotalMilliseconds:0} ms.")
{
    /// <summary>The limit that was exceeded.</summary>
    public TimeSpan Timeout { get; } = timeout;
}

/// <summary>Thrown when the test host fails in a way no test result explains (it crashed or the connection closed).</summary>
public sealed class HostFailedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// One warm test application running in MTP server mode, with its own control page. Requests are served one
/// at a time; the host process stays up between them, so switching mutants costs a write to the page.
/// </summary>
public sealed class MtpHost : IAsyncDisposable
{
    private readonly MtpServerClient _client;
#pragma warning disable CA2213 // See DisposeAsync.
    private readonly SemaphoreSlim _gate = new(1, 1);
#pragma warning restore CA2213
    private readonly Lock _runLock = new();
    private readonly HashSet<Guid> _staleRuns = [];
    private Guid? _currentRun;

    // The run in progress: its own results and callback, so that an update still being read when the run ends (a
    // batch of a hundred results, say) can only ever write into the run it belongs to, never into the next one.
    private RunState? _run;
    private int _disposed;

    private MtpHost(MtpServerClient client, ControlPage page, string testApplication)
    {
        _client = client;
        Page = page;
        TestApplication = testApplication;
        _client.TestNodesUpdated += OnTestNodesUpdated;
    }

    /// <summary>The control page the host's mutated assembly maps.</summary>
    public ControlPage Page { get; }

    /// <summary>The test application this host runs.</summary>
    public string TestApplication { get; }

    /// <summary>The host's process id.</summary>
    public int ProcessId => _client.ProcessId;

    /// <summary>
    /// Starts <paramref name="testApplication"/> (the test project's .dll or apphost) in server mode with
    /// <paramref name="page"/> attached, and completes the initialize handshake. The host owns the page from here.
    /// </summary>
    public static async Task<MtpHost> StartAsync(string testApplication, ControlPage page, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(testApplication);
        ArgumentNullException.ThrowIfNull(page);
        var options = new MtpServerClientOptions
        {
            ClientName = "mutate.net",
            ConnectionTimeout = TimeSpan.FromSeconds(60),
        };
        options.EnvironmentVariables[ControlPage.EnvironmentVariable] = page.Path;
        // Coverage and the active mutant come from the page; stale values from the parent must not leak in.
        options.EnvironmentVariables["MUTATE_ACTIVE_MUTANT"] = null;
        options.EnvironmentVariables["MUTATE_CAPTURE_COVERAGE"] = null;
        options.EnvironmentVariables["DOTNET_TieredPGO"] = "0";

        MtpServerClient client;
        try
        {
            client = await MtpServerClient.LaunchAsync(testApplication, options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            page.Dispose();
            throw new HostFailedException($"The test application {testApplication} did not start in server mode: {ex.Message}", ex);
        }

        var host = new MtpHost(client, page, testApplication);
        try
        {
            await client.InitializeAsync(cancellationToken).ConfigureAwait(false);
            return host;
        }
        catch
        {
            await host.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Discovers every test.</summary>
    public async Task<IReadOnlyList<DiscoveredTest>> DiscoverAsync(CancellationToken cancellationToken)
    {
        var tests = new ConcurrentDictionary<string, DiscoveredTest>(StringComparer.Ordinal);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        void Collect(object? sender, MtpTestNodeUpdateEventArgs e)
        {
            foreach (MtpTestNodeUpdate change in e.Changes)
            {
                if (change.Uid is { } uid && change.NodeType == "action" && change.ExecutionState == "discovered")
                {
                    tests[uid] = DiscoveredTest.FromNode(uid, change);
                }
            }
        }

        _client.TestNodesUpdated += Collect;
        try
        {
            await Wrap(() => _client.DiscoverTestsAsync(cancellationToken)).ConfigureAwait(false);
        }
        finally
        {
            _client.TestNodesUpdated -= Collect;
            _gate.Release();
        }

        return [.. tests.Values.OrderBy(t => t.Id, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Runs the given tests. With <paramref name="stopAtFirstFailure"/>, the request is cancelled as soon as a
    /// test fails. When <paramref name="timeout"/> passes first, the host is killed and
    /// <see cref="HostTimeoutException"/> is thrown: a mutant that loops forever ignores cancellation.
    /// </summary>
    public async Task<HostRunResult> RunAsync(IReadOnlyCollection<string> testIds, bool stopAtFirstFailure, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        using var stop = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stop.Token);
        RunState state;
        lock (_runLock)
        {
            // A run stopped at its first failure is only cancelled: the host may still report on it while the next
            // run goes. Updates carry their run's id; the first new id seen from here on is this run's.
            if (_currentRun is { } previous && previous != Guid.Empty)
            {
                _staleRuns.Add(previous);
            }

            _currentRun = null;
            int failed = 0;
            state = new RunState(
                new HashSet<string>(testIds, StringComparer.Ordinal),
                stopAtFirstFailure
                    ? r =>
                    {
                        if (r.Outcome == TestOutcome.Failed && Interlocked.Exchange(ref failed, 1) == 0)
                        {
                            try
                            {
                                stop.Cancel();
                            }
                            catch (ObjectDisposedException)
                            {
                                // The run is already over.
                            }
                        }
                    }
                    : null);
            _run = state;
        }

        var watch = Stopwatch.StartNew();
        try
        {
            Task run = _client.RunTestsAsync(testIds, linked.Token);
            Task finished = await Task.WhenAny(run, Task.Delay(timeout, cancellationToken)).ConfigureAwait(false);
            if (finished != run)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // The request fails once the host is gone; observe that so it is not reported as unobserved.
                _ = run.ContinueWith(static t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                await KillAsync().ConfigureAwait(false);
                throw new HostTimeoutException(timeout);
            }

            try
            {
                await Wrap(() => run).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                // Stopped at the first failure: the results so far are the answer.
            }

            return new HostRunResult([.. state.Results.Values], stop.IsCancellationRequested, watch.Elapsed);
        }
        finally
        {
            lock (_runLock)
            {
                // Late updates of this run land nowhere; the next run brings its own state.
                if (ReferenceEquals(_run, state))
                {
                    _run = null;
                }
            }

            _gate.Release();
        }
    }

    /// <summary>Kills the host process. The host cannot be used afterwards.</summary>
    public async Task KillAsync()
    {
        try
        {
            using Process process = Process.GetProcessById(_client.ProcessId);
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }

        await DisposeAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _client.TestNodesUpdated -= OnTestNodesUpdated;
        try
        {
            using var exit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await _client.ExitAsync(exit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The process may already be gone; shutdown below kills it if not.
        }

        try
        {
            await _client.ShutdownAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Best effort.
        }

        _client.Dispose();
        // _gate is not disposed: a run that killed the host still releases it on the way out.
        Page.Dispose();
    }

    private static async Task Wrap(Func<Task> request)
    {
        try
        {
            await request().ConfigureAwait(false);
        }
        catch (MtpServerClientException ex)
        {
            throw new HostFailedException("The test host stopped responding: " + ex.Message, ex);
        }
    }

    private void OnTestNodesUpdated(object? sender, MtpTestNodeUpdateEventArgs e)
    {
        RunState? run;
        lock (_runLock)
        {
            if (_staleRuns.Contains(e.RunId))
            {
                return;
            }

            _currentRun ??= e.RunId;
            if (_currentRun != e.RunId)
            {
                return;
            }

            run = _run;
        }

        if (run is null)
        {
            return;
        }

        foreach (MtpTestNodeUpdate change in e.Changes)
        {
            // Only tests of this run's request count: a late update from an earlier run must not decide this one.
            if (change.Uid is not { } uid || change.NodeType != "action" || !run.Requested.Contains(uid))
            {
                continue;
            }

            TestOutcome? outcome = change.ExecutionState switch
            {
                "passed" => TestOutcome.Passed,
                "failed" or "error" or "timed-out" => TestOutcome.Failed,
                "skipped" => TestOutcome.Skipped,
                "cancelled" => TestOutcome.Cancelled,
                _ => null,
            };
            if (outcome is null)
            {
                continue;
            }

            TimeSpan duration = change.DurationInMilliseconds is { } ms ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;
            var result = new TestResult(uid, outcome.Value, duration, change.ErrorMessage);
            run.Results[uid] = result;
            run.OnResult?.Invoke(result);
        }
    }

    /// <summary>One run request's tests, results and stop-at-first-failure callback.</summary>
    private sealed class RunState(HashSet<string> requested, Action<TestResult>? onResult)
    {
        public HashSet<string> Requested { get; } = requested;

        public ConcurrentDictionary<string, TestResult> Results { get; } = new(StringComparer.Ordinal);

        public Action<TestResult>? OnResult { get; } = onResult;
    }
}

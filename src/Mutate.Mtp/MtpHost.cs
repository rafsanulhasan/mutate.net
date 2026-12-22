using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Testing.Platform.ServerMode.Client.Protocol.ServerMode;
using Microsoft.Testing.Platform.ServerMode.Client;
using Microsoft.Testing.Platform.ServerMode.Client.Protocol.Extensions.Messages;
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

    /// <summary>
    /// The name in reports and in the result cache, which must tell the tests of a project apart: the display name,
    /// with the class in front when the framework's display name leaves it out and the platform is VSTest.
    /// </summary>
    public string ReportName { get; init; } = DisplayName;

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
public sealed record HostRunResult(IReadOnlyList<TestResult> Tests, bool StoppedEarly, TimeSpan Elapsed);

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
public sealed class MtpHost : TestHost
{
    private readonly MtpServerClient _client;
    private int _requestId;
    private int _disposed;

    private MtpHost(MtpServerClient client, ControlPage page, string testApplication)
        : base(page, testApplication)
    {
        _client = client;
        _client.TestNodesUpdated += OnTestNodesUpdated;
    }

    /// <summary>The host's process id.</summary>
    public override int ProcessId => _client.ProcessId;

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

    /// <inheritdoc />
    public override async Task<IReadOnlyList<DiscoveredTest>> DiscoverAsync(CancellationToken cancellationToken)
    {
        var tests = new ConcurrentDictionary<string, DiscoveredTest>(StringComparer.Ordinal);
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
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
            Gate.Release();
        }

        return [.. tests.Values.OrderBy(t => t.Id, StringComparer.Ordinal)];
    }

    /// <inheritdoc />
    private protected override Task SendRunAsync(HostRun run, IReadOnlyCollection<string> testIds, bool stopAtFirstFailure, CancellationToken cancellationToken)
    {
        // The client's own RunTestsAsync keeps the run id to itself, and the id is what tells this run's results
        // from an earlier run's.
        var request = new RunRequestArgs(run.Id, [.. testIds.Select(id => new TestNode { Uid = id, DisplayName = id })], GraphFilter: null);
        Task sent = Connection(_client).SendRequestAsync(JsonRpcMethods.TestingRunTests, request, cancellationToken);
        _requestId = LastRequestId(Connection(_client));
        return Wrap(() => sent);
    }

    /// <summary>
    /// Ends a run whose verdict is known, and waits for the host to say it has ended. Cancelling the client's call
    /// would not do: it returns at once, while the host still runs the rest of the request.
    /// </summary>
    private protected override async Task StopRunAsync(Task run, CancellationToken cancellationToken)
    {
        try
        {
            await Connection(_client).SendNotificationAsync(JsonRpcMethods.CancelRequest, new CancelRequestArgs(_requestId), cancellationToken).ConfigureAwait(false);
            await run.WaitAsync(StopGrace, cancellationToken).ConfigureAwait(false);
        }
        catch (HostFailedException ex) when (ex.InnerException is MtpServerErrorException)
        {
            // How the host answers a cancelled request: it has ended.
        }
        catch (Exception ex) when (ex is TimeoutException or HostFailedException or MtpServerClientException or IOException or ObjectDisposedException)
        {
            // Still busy, or gone. The failure seen before stands; the host does not.
            IsReusable = false;
            Observe(run);
        }
    }

    // The client offers no way to cancel a request and still wait for its end, so the cancel notification is sent on
    // its connection directly. Its sources are compiled into this assembly, and requests are sent one at a time.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_connection")]
    private static extern ref MtpJsonRpcConnection Connection(MtpServerClient client);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_nextRequestId")]
    private static extern ref int LastRequestId(MtpJsonRpcConnection connection);

    /// <inheritdoc />
    public override async Task KillAsync()
    {
        KillProcess(_client.ProcessId);
        await DisposeAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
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
        // Gate is not disposed: a run that killed the host still releases it on the way out.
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

    // Handled by the run that is current now, to the end: a failure in e can end that run and let the next one start
    // while the rest of e is still being read.
    private void OnTestNodesUpdated(object? sender, MtpTestNodeUpdateEventArgs e) => CurrentRun?.Add(e);
}

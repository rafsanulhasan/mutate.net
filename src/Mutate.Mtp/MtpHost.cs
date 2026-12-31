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
    /// with the class in front when the framework's display name leaves it out.
    /// </summary>
    public string ReportName { get; init; } = DisplayName;

    /// <summary>The method with its parameter types, <c>Adds(System.Int32,System.Int32)</c>, as MTP reports it.</summary>
    internal string? MethodSignature { get; init; }

    /// <summary>What a <see cref="TestFilter"/> sees of the test.</summary>
    public TestInfo ToTestInfo() => new(FullyQualifiedName, DisplayName, Traits ?? [], ClassName, MethodName);

    /// <summary>Reads a test from a discovery update's node properties.</summary>
    internal static DiscoveredTest FromNode(string uid, MtpTestNodeUpdate node)
    {
        IReadOnlyDictionary<string, object?> properties = node.Node;
        string? type = properties.GetValueOrDefault("location.type") as string;
        string? signature = properties.GetValueOrDefault("location.method") as string;
        string? method = signature;
        if (method is not null && method.IndexOf('(', StringComparison.Ordinal) is int paren and > 0)
        {
            method = method[..paren];
        }

        // TUnit puts the arguments of the class behind its name: "Shop.Tests.CartTests(3)".
        string? className = type is not null && type.EndsWith(')') && type.IndexOf('(', StringComparison.Ordinal) is int open and > 0 ? type[..open] : type;
        string displayName = node.DisplayName ?? uid;
        return new DiscoveredTest(uid, displayName, node.FilePath, node.LineStart, node.LineEnd, className, method, ReadTraits(properties))
        {
            ReportName = className is null || displayName.StartsWith(className, StringComparison.Ordinal) ? displayName : $"{type}.{displayName}",
            MethodSignature = signature,
        };
    }

    /// <summary>
    /// Numbers the tests that share a report name (a repeated test, data rows that print alike), in the order given:
    /// <c>Adds</c>, <c>Adds #2</c>.
    /// </summary>
    internal static IReadOnlyList<DiscoveredTest> WithUniqueReportNames(IEnumerable<DiscoveredTest> tests)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        return [.. tests.Select(t =>
        {
            int number = seen[t.ReportName] = seen.GetValueOrDefault(t.ReportName) + 1;
            return number == 1 ? t : t with { ReportName = $"{t.ReportName} #{number}" };
        })];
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
    /// <summary>What stopped the active mutant when the first test failed or the run ended; a test that ran beside the failed one says nothing more.</summary>
    internal HitLimitCause StopReason { get; init; }
}

/// <summary>Thrown when a run exceeds its time limit. The host has been killed and must be replaced.</summary>
public sealed class HostTimeoutException(TimeSpan timeout) : Exception($"The test run did not finish within {timeout.TotalMilliseconds:0} ms.")
{
    /// <summary>The limit that was exceeded.</summary>
    public TimeSpan Timeout { get; } = timeout;

    /// <summary>Which hit limit had stopped the code before; it goes on when it catches what the limit throws.</summary>
    internal HitLimitCause StopReason { get; init; }

    /// <summary>How long the run took.</summary>
    internal TimeSpan Elapsed { get; init; } = timeout;
}

/// <summary>Thrown when the test host fails in a way no test result explains (it crashed or the connection closed).</summary>
public sealed class HostFailedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// One warm test application running in MTP server mode, with its own control page. Requests are served one
/// at a time; the host process stays up between them, so switching mutants costs a write to the page.
/// </summary>
public sealed class MtpHost : TestHost
{
    // TUnit writes an HTML and a JSON report after every run request, and on a CI server it adds to the job's summary
    // and uploads artifacts. Each request here is a fraction of a run, so none of that is wanted.
    private static readonly string[] s_disabledReports =
    [
        "TUNIT_DISABLE_HTML_REPORTER", "TUNIT_DISABLE_JSON_REPORT", "TUNIT_DISABLE_GITHUB_REPORTER",
        "TUNIT_DISABLE_JUNIT_REPORTER", "TUNIT_DISABLE_ARTIFACT_UPLOAD",
    ];

    private readonly MtpServerClient _client;
    private readonly QuickAck _quickAck;
    private int _requestId;
    // What the host's file of classes holds; null before the first write.
    private string? _selectedClasses;

    private MtpHost(MtpServerClient client, ControlPage page, string testApplication)
        : base(page, testApplication)
    {
        _client = client;
        ProcessId = client.ProcessId;
        _quickAck = new QuickAck(Connection(client));
        _client.TestNodesUpdated += OnTestNodesUpdated;
    }

    /// <summary>The host's process id, also after it has ended; the client then says 0.</summary>
    public override int ProcessId { get; }

    /// <summary>
    /// Starts <paramref name="testApplication"/> (the test project's .dll or apphost) in server mode with
    /// <paramref name="page"/> attached, and completes the initialize handshake. The host owns the page from here. <paramref name="settings"/> is
    /// the project's .runsettings file; null for none.
    /// </summary>
    public static async Task<MtpHost> StartAsync(string testApplication, ControlPage page, RunSettings? settings, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(testApplication);
        ArgumentNullException.ThrowIfNull(page);
        await OffContext.Leave();
        MtpHost? host = null;
        try
        {
            MtpServerClient client = await MtpServerClient.LaunchAsync(testApplication, ServerOptions(page.Path, settings), cancellationToken);
            host = new MtpHost(client, page, testApplication);
            await client.InitializeAsync(cancellationToken);
            return host;
        }
        catch (Exception ex)
        {
            if (host is not null)
            {
                await host.DisposeAsync();
            }

            page.Dispose();
            if (ex is OperationCanceledException)
            {
                throw;
            }

            throw new HostFailedException($"The test application {testApplication} did not start in server mode: {ex.Message}", ex);
        }
    }

    /// <summary>How a test application is started: what it finds in its environment and how long it may take to connect back.</summary>
    internal static MtpServerClientOptions ServerOptions(string pagePath, RunSettings? settings = null)
    {
        var options = new MtpServerClientOptions
        {
            ClientName = "mutate.net",
            ConnectionTimeout = TimeSpan.FromSeconds(60),
        };
        if (settings is not null)
        {
            foreach ((string name, string value) in settings.EnvironmentVariables)
            {
                options.EnvironmentVariables[name] = value;
            }

            string file = pagePath + ".runsettings";
            settings.WriteForMtp(file);
            options.EnvironmentVariables[RunSettings.FileVariable] = file;
            options.EnvironmentVariables[RunSettings.TextVariable] = null;
        }

        options.EnvironmentVariables[ControlPage.EnvironmentVariable] = pagePath;
        options.EnvironmentVariables[XunitClassSelection.EnvironmentVariable] = XunitClassSelection.FileFor(pagePath);
        // Coverage and the active mutant come from the page; stale values from the parent must not leak in.
        options.EnvironmentVariables["MUTATE_ACTIVE_MUTANT"] = null;
        options.EnvironmentVariables["MUTATE_CAPTURE_COVERAGE"] = null;
        options.EnvironmentVariables["DOTNET_TieredPGO"] = "0";
        HostGarbage.Limit(Read, Set);
        HostStack.Enlarge(Read, Set);
        HostStack.EndWithoutReport();
        foreach (string report in s_disabledReports)
        {
            options.EnvironmentVariables[report] = "true";
        }

        return options;

        string? Read(string name) => options.EnvironmentVariables.TryGetValue(name, out string? value) ? value : Environment.GetEnvironmentVariable(name);
        void Set(string name, string value) => options.EnvironmentVariables[name] = value;
    }

    /// <inheritdoc />
    public override async Task<IReadOnlyList<DiscoveredTest>> DiscoverAsync(CancellationToken cancellationToken)
    {
        await OffContext.Leave();
        var tests = new ConcurrentDictionary<string, DiscoveredTest>(StringComparer.Ordinal);
        await Gate.WaitAsync(cancellationToken);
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

        SelectClasses([]);
        _client.TestNodesUpdated += Collect;
        try
        {
            await Wrap(() => _client.DiscoverTestsAsync(cancellationToken));
        }
        finally
        {
            _client.TestNodesUpdated -= Collect;
            Gate.Release();
        }

        return DiscoveredTest.WithUniqueReportNames(TUnitExplicit.Exclude(TestApplication, [.. tests.Values.OrderBy(t => t.Id, StringComparer.Ordinal)]));
    }

    /// <inheritdoc />
    private protected override Task SendRunAsync(HostRun run, IReadOnlyCollection<string> testIds, bool stopAtFirstFailure, CancellationToken cancellationToken)
    {
        SelectClasses(testIds);
        // The client's own RunTestsAsync keeps the run id to itself, and the id is what tells this run's results
        // from an earlier run's.
        var request = new RunRequestArgs(run.Id, [.. testIds.Select(id => new TestNode { Uid = id, DisplayName = id })], GraphFilter: null);
        Task sent = Connection(_client).SendRequestAsync(JsonRpcMethods.TestingRunTests, request, cancellationToken);
        _requestId = LastRequestId(Connection(_client));
        _quickAck.Arm();
        return Wrap(() => sent);
    }

    /// <summary>Says in which classes xUnit looks for the tests of the next request; every class when empty. The host is idle, so nobody reads it now.</summary>
    private void SelectClasses(IReadOnlyCollection<string> testIds)
    {
        if (Classes?.ClassesOf(testIds) is { } classes && _selectedClasses != classes)
        {
            File.WriteAllText(XunitClassSelection.FileFor(Page.Path), classes);
            _selectedClasses = classes;
        }
    }

    /// <summary>
    /// Ends a run whose verdict is known, and waits for the host to say it has ended. Cancelling the client's call
    /// would not do: it returns at once, while the host still runs the rest of the request.
    /// </summary>
    private protected override async Task StopRunAsync(Task run, CancellationToken cancellationToken)
    {
        try
        {
            await Connection(_client).SendNotificationAsync(JsonRpcMethods.CancelRequest, new CancelRequestArgs(_requestId), cancellationToken);
            _quickAck.Arm();
            await run.WaitAsync(StopGrace, cancellationToken);
        }
        catch (HostFailedException ex) when (ex.InnerException is MtpServerErrorException)
        {
            // How the host answers a cancelled request: it has ended.
        }
        catch (Exception ex) when (ex is TimeoutException or HostFailedException or MtpServerClientException or IOException or ObjectDisposedException)
        {
            // Still busy, or gone. The failure seen before stands; the host does not.
            IsReusable = false;
        }
    }

    // The client offers no way to cancel a request and still wait for its end, so the cancel notification is sent on
    // its connection directly. Its sources are compiled into this assembly, and requests are sent one at a time.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_connection")]
    private static extern ref MtpJsonRpcConnection Connection(MtpServerClient client);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_nextRequestId")]
    private static extern ref int LastRequestId(MtpJsonRpcConnection connection);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_host")]
    private static extern ref IMtpServerHost? Server(MtpServerClient client);

    /// <inheritdoc />
    internal override Task<bool> StackOverflowedAsync() =>
        HostStack.OverflowedAsync(() => _client.ServerExitCode, () => (Server(_client) as MtpServerProcess)?.GetStandardError());

    /// <inheritdoc />
    public override Task KillAsync() => DisposeAsync().AsTask();

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        await _client.ShutdownAsync().ConfigureAwait(false); // kills the process and all it started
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
    private void OnTestNodesUpdated(object? sender, MtpTestNodeUpdateEventArgs e)
    {
        _quickAck.Arm();
        CurrentRun?.Add(e);
    }
}

using System.Net;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>How live results travel to a dashboard.</summary>
internal enum LiveTransport
{
    /// <summary>SignalR picks: WebSocket, else server-sent events, else long polling.</summary>
    Auto,

    /// <summary>WebSocket only.</summary>
    WebSocket,

    /// <summary>Plain HTTP requests only, for proxies that let no WebSocket through.</summary>
    Http,
}

/// <summary>A connection to a dashboard's live hub.</summary>
internal interface ILiveConnection : IAsyncDisposable
{
    /// <summary>Connects; throws when there is no dashboard there.</summary>
    Task ConnectAsync(CancellationToken cancellationToken);

    /// <summary>True while messages get through; false makes the reporter connect again.</summary>
    bool IsConnected { get; }

    /// <summary>Calls a method of the hub and waits until it is done; throws when the dashboard refuses it.</summary>
    Task SendAsync(string method, object message, CancellationToken cancellationToken);
}

/// <summary>The dashboard refuses the run, and will again.</summary>
internal sealed class LiveRefusedException(string message) : Exception(message);

/// <summary>A connection over SignalR.</summary>
internal sealed class SignalRLiveConnection : ILiveConnection
{
    private readonly HubConnection _hub;

    public SignalRLiveConnection(string dashboard, string apiKey, LiveTransport transport) =>
        _hub = new HubConnectionBuilder()
            .WithUrl($"{dashboard.TrimEnd('/')}/{LiveRun.HubPath}", options =>
            {
                options.Transports = Transports(transport);
                options.Headers["X-Api-Key"] = apiKey;
            })
            .Build();

    internal static HttpTransportType Transports(LiveTransport transport) => transport switch
    {
        LiveTransport.WebSocket => HttpTransportType.WebSockets,
        LiveTransport.Http => HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling,
        _ => HttpTransportType.WebSockets | HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling,
    };

    public bool IsConnected => _hub.State == HubConnectionState.Connected;

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _hub.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            throw new LiveRefusedException("it has no live view: update it to preview8 or later.");
        }
    }

    public async Task SendAsync(string method, object message, CancellationToken cancellationToken)
    {
        try
        {
            await _hub.InvokeAsync(method, message, cancellationToken).ConfigureAwait(false);
        }
        catch (HubException ex)
        {
            // "An unexpected error occurred invoking 'X' on the server. HubException: the reason"
            string text = ex.Message;
            int at = text.IndexOf("HubException: ", StringComparison.Ordinal);
            throw new LiveRefusedException(at < 0 ? text : text[(at + "HubException: ".Length)..]);
        }
    }

    public ValueTask DisposeAsync() => _hub.DisposeAsync();
}

/// <summary>
/// Sends a run to a dashboard while it goes on. It works beside the run: the run never waits for the network, and a
/// dashboard that is slow, away or gone costs it nothing but a warning.
/// </summary>
internal sealed class LiveReporter : IAsyncDisposable
{
    private const int MaxText = 300;
    private static readonly TimeSpan s_retry = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_lastWords = TimeSpan.FromSeconds(5);
    private readonly Lock _lock = new();
    private readonly LiveRunStart _start;
    private readonly ILiveConnection _connection;
    private readonly Action<string> _warn;
    private readonly TimeSpan _interval;
    private readonly CancellationTokenSource _stop = new();
    private readonly Queue<LiveResult> _results = new();
    private readonly SemaphoreSlim _news = new(1, 1);
    private readonly Task _loop;
    private IReadOnlyList<Mutant> _mutants = [];
    private IReadOnlyList<Mutant> _earlier = [];
    private int _earlierDone;
    private int _earlierToTest;
    private int _idOffset;
    private string _phase = "starting";
    private int _done;
    private int _toTest;
    private int? _exitCode;

    /// <summary>Starts sending.</summary>
    /// <param name="start">The run.</param>
    /// <param name="connection">The dashboard; the reporter disposes it.</param>
    /// <param name="warn">Told once when results do not get through.</param>
    /// <param name="interval">The least time between two updates.</param>
    public LiveReporter(LiveRunStart start, ILiveConnection connection, Action<string> warn, TimeSpan interval)
    {
        _start = start;
        _connection = connection;
        _warn = warn;
        _interval = interval;
        _loop = Task.Run(LoopAsync);
    }

    /// <summary>Says what the run does now.</summary>
    public void Phase(string phase)
    {
        lock (_lock)
        {
            _phase = phase;
        }

        Wake();
    }

    /// <summary>The run's mutants, whose verdicts are counted for each update.</summary>
    public void Mutants(IReadOnlyList<Mutant> mutants)
    {
        lock (_lock)
        {
            _mutants = [.. _earlier, .. mutants];
        }

        Wake();
    }

    /// <summary>
    /// The run goes on with projects that are tested on their own and number their mutants from 1 again: what follows adds to
    /// what was, and its ids move up by <paramref name="idOffset"/>.
    /// </summary>
    public void NextPart(int idOffset)
    {
        lock (_lock)
        {
            _earlier = _mutants;
            _earlierDone = _done;
            _earlierToTest = _toTest;
            _idOffset = idOffset;
        }
    }

    /// <summary>Takes the scheduler's progress.</summary>
    public void Report(SchedulerProgress progress)
    {
        lock (_lock)
        {
            _done = Math.Max(_done, _earlierDone + progress.Done);
            _toTest = _earlierToTest + progress.Total;
            if (progress.Last is { } m)
            {
                _results.Enqueue(new LiveResult(_idOffset + m.Id, m.FilePath, m.Location.StartLine, m.MutatorId, Shorten(m.Description), m.Status.ToString(), m.KillingTest is { } test ? Shorten(test) : null));
            }
        }

        Wake();
    }

    /// <summary>Sends what is left, for a few seconds at most, and says goodbye.</summary>
    public async Task EndAsync(int exitCode)
    {
        lock (_lock)
        {
            _exitCode = exitCode;
        }

        Wake();
        _stop.CancelAfter(s_lastWords);
        await _loop.ConfigureAwait(false);
        await _connection.DisposeAsync().ConfigureAwait(false);
        _stop.Dispose();
        _news.Dispose();
    }

    /// <summary>Ends a run that failed before it could say so.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_exitCode is null)
        {
            await EndAsync(CliApp.Failure).ConfigureAwait(false);
        }
    }

    private void Wake()
    {
        lock (_news)
        {
            if (_news.CurrentCount == 0)
            {
                _news.Release();
            }
        }
    }

    private async Task LoopAsync()
    {
        bool warned = false, started = false;
        LiveRunUpdate? unsent = null;
        try
        {
            while (true)
            {
                await _news.WaitAsync(_stop.Token).ConfigureAwait(false);
                try
                {
                    if (!_connection.IsConnected)
                    {
                        started = false;
                        await _connection.ConnectAsync(_stop.Token).ConfigureAwait(false);
                    }

                    if (!started)
                    {
                        await _connection.SendAsync(LiveRun.Start, _start, _stop.Token).ConfigureAwait(false);
                        started = true;
                    }

                    bool more;
                    do
                    {
                        unsent ??= Next();
                        await _connection.SendAsync(LiveRun.Update, unsent, _stop.Token).ConfigureAwait(false);
                        unsent = null;
                        lock (_lock)
                        {
                            more = _results.Count > 0;
                        }
                    }
                    while (more);

                    int? exitCode;
                    lock (_lock)
                    {
                        exitCode = _exitCode;
                    }

                    if (exitCode is { } code)
                    {
                        // Something may have come in between the last update and the end: the counts are then the final ones.
                        await _connection.SendAsync(LiveRun.Update, Next(), _stop.Token).ConfigureAwait(false);
                        await _connection.SendAsync(LiveRun.End, new LiveRunEnd(_start.Id, code), _stop.Token).ConfigureAwait(false);
                        return;
                    }

                    await PauseAsync(_interval).ConfigureAwait(false);
                }
                catch (LiveRefusedException ex)
                {
                    _warn($"the dashboard does not show this run live: {ex.Message}");
                    return;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !_stop.IsCancellationRequested)
                {
                    if (!warned)
                    {
                        warned = true;
                        _warn($"the dashboard does not get live results, trying again every {s_retry.TotalSeconds:0} seconds: {ex.Message}");
                    }

                    await PauseAsync(s_retry).ConfigureAwait(false);
                    Wake();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Out of time at the end of the run.
        }
    }

    // The end of the run cuts a pause short.
    private async Task PauseAsync(TimeSpan time)
    {
        long until = Environment.TickCount64 + (long)time.TotalMilliseconds;
        while (Environment.TickCount64 < until)
        {
            lock (_lock)
            {
                if (_exitCode is not null)
                {
                    return;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(Math.Clamp(until - Environment.TickCount64, 1, 50)), _stop.Token).ConfigureAwait(false);
        }
    }

    private LiveRunUpdate Next()
    {
        lock (_lock)
        {
            var results = new List<LiveResult>();
            while (results.Count < LiveRun.MaxResults && _results.TryDequeue(out LiveResult? result))
            {
                results.Add(result);
            }

            return new LiveRunUpdate(_start.Id, Shorten(_phase), _done, _toTest, LiveCounts.From(MutationScore.From(_mutants)), results);
        }
    }

    private static string Shorten(string text) => text.Length > MaxText ? text[..MaxText] + "…" : text;
}

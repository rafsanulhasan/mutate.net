using System.Net;
using System.Threading.Channels;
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
            await _hub.StartAsync(cancellationToken);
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
            await _hub.InvokeAsync(method, message, cancellationToken);
        }
        catch (HubException ex)
        {
            // "An unexpected error occurred invoking 'X' on the server. HubException: the reason"
            throw new LiveRefusedException(ex.Message.Split("HubException: ", 2)[^1]);
        }
    }

    public ValueTask DisposeAsync() => _hub.DisposeAsync();
}

/// <summary>How long a <see cref="LiveReporter"/> waits.</summary>
/// <param name="Interval">The least time between two updates.</param>
/// <param name="Retry">Before it tries again after a failure.</param>
/// <param name="LastWords">For the dashboard at the end of the run.</param>
internal readonly record struct LiveTimes(TimeSpan Interval, TimeSpan Retry, TimeSpan LastWords)
{
    public static LiveTimes Default { get; } = new(TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
}

/// <summary>
/// Sends a run to a dashboard while it goes on. It works beside the run: the run never waits for the network, and a
/// dashboard that is slow, away or gone costs it nothing but a warning.
/// </summary>
internal sealed class LiveReporter : IAsyncDisposable
{
    private const int MaxText = 300;
    private readonly Lock _lock = new();
    private readonly LiveRunStart _start;
    private readonly ILiveConnection _connection;
    private readonly Action<string> _warn;
    private readonly LiveTimes _times;
    private readonly CancellationTokenSource _ending = new();
    private readonly Queue<LiveResult> _results = new();
    // Holds one thing at most: that there is something new.
    private readonly Channel<ValueTuple> _news = Channel.CreateBounded<ValueTuple>(1);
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
    /// <param name="times">How long it waits.</param>
    public LiveReporter(LiveRunStart start, ILiveConnection connection, Action<string> warn, LiveTimes times)
    {
        _start = start;
        _connection = connection;
        _warn = warn;
        _times = times;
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
        await _ending.CancelAsync();
        await _loop;
        await _connection.DisposeAsync();
    }

    /// <summary>Ends a run that failed before it could say so.</summary>
    public async ValueTask DisposeAsync()
    {
        using (_ending)
        {
            if (_exitCode is null)
            {
                await EndAsync(CliApp.Failure);
            }
        }
    }

    private void Wake() => _news.Writer.TryWrite(default);

    private async Task LoopAsync()
    {
        using var stop = new CancellationTokenSource();
        using CancellationTokenRegistration end = _ending.Token.Register(() => stop.CancelAfter(_times.LastWords));
        bool warned = false, started = false;
        News? unsent = null;
        while (true)
        {
            bool lastTry = _ending.IsCancellationRequested;
            try
            {
                if (!_connection.IsConnected)
                {
                    started = false;
                    await _connection.ConnectAsync(stop.Token);
                }

                if (!started)
                {
                    await _connection.SendAsync(LiveRun.Start, _start, stop.Token);
                    started = true;
                }

                News news = unsent ??= Next();
                await _connection.SendAsync(LiveRun.Update, news.Update, stop.Token);
                unsent = null;
                if (news.HasMore)
                {
                    continue;
                }

                if (news.ExitCode is { } code)
                {
                    await _connection.SendAsync(LiveRun.End, new LiveRunEnd(_start.Id, code), stop.Token);
                    return;
                }

                await PauseAsync(_times.Interval);
                await _news.Reader.ReadAsync(stop.Token);
            }
            catch (LiveRefusedException ex)
            {
                _warn($"the dashboard does not show this run live: {ex.Message}");
                return;
            }
            catch (Exception ex)
            {
                if (lastTry || stop.IsCancellationRequested)
                {
                    return; // the run is over, and does not wait for a dashboard that is away
                }

                if (!warned)
                {
                    warned = true;
                    _warn($"the dashboard does not get live results, trying again every {_times.Retry.TotalSeconds:0} seconds: {ex.Message}");
                }

                await PauseAsync(_times.Retry);
            }
        }
    }

    /// <summary>Waits; the end of the run cuts it short.</summary>
    private async Task PauseAsync(TimeSpan time) => await Task.Delay(time, _ending.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    /// <summary>What an update says, whether there are more results than fit in it, and the exit code when it is the last word.</summary>
    private sealed record News(LiveRunUpdate Update, bool HasMore, int? ExitCode);

    private News Next()
    {
        lock (_lock)
        {
            var results = new List<LiveResult>();
            while (results.Count < LiveRun.MaxResults && _results.TryDequeue(out LiveResult? result))
            {
                results.Add(result);
            }

            return new News(
                new LiveRunUpdate(_start.Id, Shorten(_phase), _done, _toTest, LiveCounts.From(MutationScore.From(_mutants)), results),
                _results.Count > 0,
                _exitCode);
        }
    }

    private static string Shorten(string text) => text.Length > MaxText ? $"{text[..MaxText]}…" : text;
}

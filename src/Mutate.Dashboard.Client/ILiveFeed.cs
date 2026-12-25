using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>News of live runs as they come. On the server it is the same memory; in the browser, the SignalR hub.</summary>
public interface ILiveFeed
{
    /// <summary>Calls back for each change of any run, or of one run with its results, until disposed.</summary>
    /// <param name="id">One run, or null for all; those come without results.</param>
    /// <param name="onNews">The news.</param>
    /// <param name="onGap">News may have been missed: read everything again.</param>
    Task<IAsyncDisposable> WatchAsync(string? id, Func<LiveRunNews, Task> onNews, Func<Task> onGap);
}

/// <summary>The hub's methods for the pages.</summary>
public static class LiveFeed
{
    /// <summary>What a page calls to get the news of one run, or of all with null.</summary>
    public const string Watch = "Watch";

    /// <summary>What the hub calls with a <see cref="LiveRunNews"/>.</summary>
    public const string News = "News";
}

/// <summary>The news over SignalR.</summary>
internal sealed class HubLiveFeed(NavigationManager navigation) : ILiveFeed
{
    public async Task<IAsyncDisposable> WatchAsync(string? id, Func<LiveRunNews, Task> onNews, Func<Task> onGap)
    {
        HubConnection hub = new HubConnectionBuilder()
            .WithUrl(navigation.ToAbsoluteUri(LiveRun.HubPath), o => o.HttpMessageHandlerFactory = inner => new SignInHandler(navigation) { InnerHandler = inner })
            .WithAutomaticReconnect(new Again())
            .Build();
        hub.On(LiveFeed.News, onNews);
        var watch = new LiveWatch(new SignalRHub(hub), id, onGap);
        hub.Reconnected += _ => watch.AskAgainAsync();
        await watch.BeginAsync().ConfigureAwait(false);
        return watch;
    }
}

/// <summary>What a watch needs of a connection.</summary>
internal interface ILiveHub : IAsyncDisposable
{
    /// <summary>True until it connects, and again when it gave up.</summary>
    bool IsDisconnected { get; }

    /// <summary>Connects.</summary>
    Task StartAsync(CancellationToken cancellationToken);

    /// <summary>Asks for the news of a run, or of all with null.</summary>
    Task WatchAsync(string? id, CancellationToken cancellationToken);
}

/// <summary>The connection to the dashboard's hub.</summary>
internal sealed class SignalRHub(HubConnection hub) : ILiveHub
{
    public bool IsDisconnected => hub.State == HubConnectionState.Disconnected;

    public Task StartAsync(CancellationToken cancellationToken) => hub.StartAsync(cancellationToken);

    public Task WatchAsync(string? id, CancellationToken cancellationToken) => hub.InvokeAsync(LiveFeed.Watch, id, cancellationToken);

    public ValueTask DisposeAsync() => hub.DisposeAsync();
}

/// <summary>Watches a run, or all, until disposed, and never gives up: a page left open sees the runs again when the dashboard is back.</summary>
internal sealed class LiveWatch(ILiveHub hub, string? id, Func<Task> onGap) : IAsyncDisposable
{
    private readonly CancellationTokenSource _closed = new();

    /// <summary>
    /// Connects and asks for the news. When the dashboard cannot be reached, for example because it restarts, it goes on
    /// trying: SignalR reconnects a connection that was there once, but the first one is up to its caller.
    /// </summary>
    public async Task BeginAsync()
    {
        if (!await TryAsync().ConfigureAwait(false))
        {
            _ = KeepTryingAsync();
        }
    }

    /// <summary>Asks for the news again on a new connection, and tells that some may be missing.</summary>
    public async Task AskAgainAsync()
    {
        await hub.WatchAsync(id, _closed.Token).ConfigureAwait(false);
        await onGap().ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _closed.CancelAsync().ConfigureAwait(false);
        await hub.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>How long to wait before a try, by how many there were.</summary>
    internal static TimeSpan DelayAfter(long tries) => TimeSpan.FromSeconds(Math.Min(10, tries * 2));

    private async Task<bool> TryAsync()
    {
        try
        {
            if (hub.IsDisconnected)
            {
                await hub.StartAsync(_closed.Token).ConfigureAwait(false);
            }

            await hub.WatchAsync(id, _closed.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception)
        {
            // Each transport has its own exceptions, and whatever it is, the next try tells whether it is over.
            return false;
        }
    }

    private async Task KeepTryingAsync()
    {
        for (int tries = 0; !_closed.IsCancellationRequested; tries++)
        {
            await Task.Delay(DelayAfter(tries), _closed.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (!_closed.IsCancellationRequested && await TryAsync().ConfigureAwait(false))
            {
                await onGap().ConfigureAwait(false);
                return;
            }
        }
    }
}

/// <summary>When SignalR tries to connect again.</summary>
internal sealed class Again : IRetryPolicy
{
    public TimeSpan? NextRetryDelay(RetryContext retryContext) => LiveWatch.DelayAfter(retryContext.PreviousRetryCount);
}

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
        hub.Reconnected += async _ =>
        {
            await hub.InvokeAsync(LiveFeed.Watch, id).ConfigureAwait(false);
            await onGap().ConfigureAwait(false);
        };
        var watch = new Connection(hub);
        if (!await watch.TryAsync(id).ConfigureAwait(false))
        {
            _ = watch.KeepTryingAsync(id, onGap);
        }

        return watch;
    }

    // SignalR reconnects a connection that was there once; the first one is up to its caller.
    private sealed class Connection(HubConnection hub) : IAsyncDisposable
    {
        private readonly CancellationTokenSource _closed = new();

        /// <summary>Connects and asks for the news; false when the dashboard cannot be reached, for example because it restarts.</summary>
        public async Task<bool> TryAsync(string? id)
        {
            try
            {
                if (hub.State == HubConnectionState.Disconnected)
                {
                    await hub.StartAsync(_closed.Token).ConfigureAwait(false);
                }

                await hub.InvokeAsync(LiveFeed.Watch, id, _closed.Token).ConfigureAwait(false);
                return true;
            }
            catch (Exception)
            {
                // Each transport has its own exceptions, and whatever it is, the next try tells whether it is over.
                return false;
            }
        }

        public async Task KeepTryingAsync(string? id, Func<Task> onGap)
        {
            for (int tries = 0; !_closed.IsCancellationRequested; tries++)
            {
                await Task.Delay(Again.After(tries), _closed.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                if (!_closed.IsCancellationRequested && await TryAsync(id).ConfigureAwait(false))
                {
                    await onGap().ConfigureAwait(false);
                    return;
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _closed.CancelAsync().ConfigureAwait(false);
            await hub.DisposeAsync().ConfigureAwait(false);
        }
    }

    // Never gives up: a page left open sees the runs again when the dashboard is back.
    private sealed class Again : IRetryPolicy
    {
        public TimeSpan? NextRetryDelay(RetryContext retryContext) => After(retryContext.PreviousRetryCount);

        public static TimeSpan After(long tries) => TimeSpan.FromSeconds(Math.Min(10, tries * 2));
    }
}

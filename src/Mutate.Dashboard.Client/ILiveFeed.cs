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
            .WithUrl(navigation.ToAbsoluteUri(LiveRun.HubPath))
            .WithAutomaticReconnect(new Again())
            .Build();
        hub.On(LiveFeed.News, onNews);
        hub.Reconnected += async _ =>
        {
            await hub.InvokeAsync(LiveFeed.Watch, id).ConfigureAwait(false);
            await onGap().ConfigureAwait(false);
        };
        await hub.StartAsync().ConfigureAwait(false);
        await hub.InvokeAsync(LiveFeed.Watch, id).ConfigureAwait(false);
        return hub;
    }

    // Never gives up: a page left open sees the runs again when the dashboard is back.
    private sealed class Again : IRetryPolicy
    {
        public TimeSpan? NextRetryDelay(RetryContext retryContext) => TimeSpan.FromSeconds(Math.Min(10, retryContext.PreviousRetryCount * 2));
    }
}

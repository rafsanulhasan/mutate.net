using System.Threading.Channels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>Where runs send their results, with the upload key, and where pages in a browser get them.</summary>
internal sealed class LiveHub(LiveRuns runs, ApiKeyValidator keys) : Hub
{
    private const string AllRuns = "all";

    /// <summary>A run begins; see <see cref="LiveRun.Start"/>.</summary>
    [HubMethodName(LiveRun.Start), Authorize(ReadAccess.HubPolicy)]
    public void StartRun(LiveRunStart start)
    {
        if (!ReportPath.IsValidName(start.Project) || !ReportPath.IsValidName(start.Version) || start.Module?.Length > ReportPath.MaxLength || start.Id.Length is 0 or > 64)
        {
            throw new HubException("the project, the version or the module is missing or too long.");
        }

        if (!keys.IsValid(start.Project, Context.GetHttpContext()?.Request.Headers[DashboardApp.ApiKeyHeader]))
        {
            throw new HubException($"missing or invalid upload key for {start.Project}.");
        }

        if (!runs.Start(start, Context.ConnectionId))
        {
            throw new HubException("too many runs at once.");
        }
    }

    /// <summary>News of a run that this connection began; see <see cref="LiveRun.Update"/>.</summary>
    [HubMethodName(LiveRun.Update), Authorize(ReadAccess.HubPolicy)]
    public void UpdateRun(LiveRunUpdate update) => runs.Update(update, Context.ConnectionId);

    /// <summary>The end of a run that this connection began; see <see cref="LiveRun.End"/>.</summary>
    [HubMethodName(LiveRun.End), Authorize(ReadAccess.HubPolicy)]
    public void EndRun(LiveRunEnd end) => runs.End(end, Context.ConnectionId);

    /// <summary>A page wants the news of one run, or of all.</summary>
    [HubMethodName(LiveFeed.Watch), Authorize(ReadAccess.ReadPolicy)]
    public Task WatchAsync(string? id) => Groups.AddToGroupAsync(Context.ConnectionId, Group(id));

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _ = runs.DisconnectedAsync(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    /// <summary>The connections that watch a run, or all runs.</summary>
    public static string Group(string? id) => id is null ? AllRuns : "run " + id;
}

/// <summary>News that waits for a reader.</summary>
internal static class LiveQueue
{
    /// <summary>How much news waits at most.</summary>
    public const int Length = 10_000;

    /// <summary>A queue that drops the oldest news when its reader is that far behind: whoever writes never waits.</summary>
    public static Channel<LiveRunNews> Create() => Channel.CreateBounded<LiveRunNews>(new BoundedChannelOptions(Length) { FullMode = BoundedChannelFullMode.DropOldest });
}

/// <summary>Passes the news on to the pages in browsers, in order.</summary>
internal sealed class LiveBroadcast(LiveRuns runs, IHubContext<LiveHub> hub) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var queue = LiveQueue.Create();
        void Enqueue(LiveRunNews news) => queue.Writer.TryWrite(news);
        runs.Changed += Enqueue;
        try
        {
            await foreach (LiveRunNews news in queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                await hub.Clients.Group(LiveHub.Group(news.View.Run.Id)).SendAsync(LiveFeed.News, news, stoppingToken).ConfigureAwait(false);
                await hub.Clients.Group(LiveHub.Group(null)).SendAsync(LiveFeed.News, news with { Results = [] }, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            runs.Changed -= Enqueue;
        }
    }
}

/// <summary>The news for pages that run on the server: straight from memory.</summary>
internal sealed class ServerLiveFeed(LiveRuns runs) : ILiveFeed
{
    public Task<IAsyncDisposable> WatchAsync(string? id, Func<LiveRunNews, Task> onNews, Func<Task> onGap) =>
        Task.FromResult<IAsyncDisposable>(new Subscription(runs, id, onNews));

    private sealed class Subscription : IAsyncDisposable
    {
        private readonly LiveRuns _runs;
        private readonly string? _id;
        private readonly Channel<LiveRunNews> _queue = LiveQueue.Create();

        public Subscription(LiveRuns runs, string? id, Func<LiveRunNews, Task> onNews)
        {
            _runs = runs;
            _id = id;
            runs.Changed += Enqueue;
            _ = Task.Run(async () =>
            {
                await foreach (LiveRunNews news in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
                {
                    try
                    {
                        await onNews(news).ConfigureAwait(false);
                    }
                    catch (ObjectDisposedException)
                    {
                        // The page closed in between.
                    }
                }
            });
        }

        private void Enqueue(LiveRunNews news)
        {
            if (_id is null || news.View.Run.Id == _id)
            {
                _queue.Writer.TryWrite(_id is null ? news with { Results = [] } : news);
            }
        }

        public ValueTask DisposeAsync()
        {
            // What reads the queue goes away with it, once nothing writes to it any more.
            _runs.Changed -= Enqueue;
            return ValueTask.CompletedTask;
        }
    }
}

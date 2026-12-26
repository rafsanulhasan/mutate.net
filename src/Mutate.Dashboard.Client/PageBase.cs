using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace MutateNet.Dashboard;

/// <summary>A page that shows data by its address, and keeps it up to date while it is open.</summary>
public abstract class PageBase : ComponentBase, IAsyncDisposable
{
    private static readonly TimeSpan s_poll = TimeSpan.FromSeconds(2);
    private readonly CancellationTokenSource _closed = new();
    private IAsyncDisposable? _watch;
    private string? _watched;
    private bool _open;
    private readonly Queue<LiveRunNews> _held = [];
    private int _loading;

    /// <summary>The data's source.</summary>
    [Inject]
    protected IDashboardData Source { get; set; } = null!;

    /// <summary>The news of live runs.</summary>
    [Inject]
    protected ILiveFeed Feed { get; set; } = null!;

    /// <summary>The address.</summary>
    [Inject]
    protected NavigationManager Navigation { get; set; } = null!;

    /// <summary>The address the data is for; kept from the server's rendering, so that the browser does not ask again.</summary>
    [PersistentState]
    public string? LoadedFor { get; set; }

    /// <summary>The address below the dashboard's own.</summary>
    protected string Address => Navigation.ToBaseRelativePath(Navigation.Uri);

    /// <summary>Reads the data. Call <see cref="LoadLatestAsync"/> to have it done.</summary>
    protected abstract Task LoadAsync();

    /// <summary>True while something is going on that no news tells of, so that the page asks again every few seconds.</summary>
    protected virtual bool Busy => false;

    /// <summary>The one live run the page is about, or null for all.</summary>
    protected virtual string? WatchedRun => null;

    /// <summary>Takes news of a live run, which may be older than the data.</summary>
    protected virtual Task OnNewsAsync(LiveRunNews news) => Task.CompletedTask;

    /// <inheritdoc/>
    protected override async Task OnParametersSetAsync()
    {
        string address = Address.Split('#')[0];
        if (LoadedFor != address)
        {
            LoadedFor = address;
            await LoadLatestAsync();
        }

        if (_open && _watched != WatchedRun)
        {
            await WatchAsync();
        }
    }

    /// <inheritdoc/>
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // An address that names nothing has no data to follow.
        if (!_open && LoadedFor is not null)
        {
            _open = true;
            _ = PollAsync();
            await WatchAsync();
        }
    }

    /// <summary>
    /// Reads the data. News that comes meanwhile may or may not be in it, so it waits and is taken in afterwards; otherwise the
    /// answer would undo it.
    /// </summary>
    protected async Task LoadLatestAsync()
    {
        _loading++;
        try
        {
            await LoadAsync();
        }
        finally
        {
            _loading--;
            while (_loading == 0 && _held.TryDequeue(out LiveRunNews? news))
            {
                await OnNewsAsync(news);
            }
        }
    }

    /// <summary>Reads the data again and shows it.</summary>
    protected Task ReloadAsync() => InvokeAsync(async () =>
    {
        await LoadLatestAsync();
        StateHasChanged();
    });

    private async Task WatchAsync()
    {
        if (_watch is not null)
        {
            await _watch.DisposeAsync();
            _watch = null;
        }

        _watched = WatchedRun;
        try
        {
            _watch = await Feed.WatchAsync(_watched, news => InvokeAsync(async () =>
            {
                if (_loading > 0)
                {
                    _held.Enqueue(news);
                    return;
                }

                await OnNewsAsync(news);
                StateHasChanged();
            }), ReloadAsync);
            if (_closed.IsCancellationRequested)
            {
                await _watch.DisposeAsync();
                return;
            }

            // What happened between reading the data and now.
            await ReloadAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or TimeoutException)
        {
            // Without news the page still shows what there was when it opened.
        }
    }

    private async Task PollAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(s_poll);
            while (true)
            {
                await timer.WaitForNextTickAsync(_closed.Token);
                if (Busy)
                {
                    try
                    {
                        await ReloadAsync();
                    }
                    catch (HttpRequestException)
                    {
                        // The dashboard restarts: ask again.
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _closed.CancelAsync();
        if (_watch is not null)
        {
            await _watch.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }
}

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using MutateNet.Testing;

namespace MutateNet.Dashboard.Tests;

/// <summary>How a page in the browser gets the news and keeps trying, with a connection made up here.</summary>
public sealed class LiveWatchTests
{
    private readonly CallersContext _context = new();
    private readonly ILiveHub _hub = Substitute.For<ILiveHub>();
    private int _gaps;

    public LiveWatchTests() => _hub.IsDisconnected.Returns(true);

    private LiveWatch Watch() => new(_hub, "1", () =>
    {
        _gaps++;
        return _context.Later();
    });

    [Fact]
    public async Task It_connects_and_asks_once()
    {
        _hub.StartAsync(Arg.Any<CancellationToken>()).Returns(_ => _context.Later());
        _hub.WatchAsync("1", Arg.Any<CancellationToken>()).Returns(_ => _context.Later());

        await _context.CheckAsync(() => Watch().BeginAsync());
        await Task.Delay(100, TestContext.Current.CancellationToken);

        await _hub.Received(1).StartAsync(Arg.Any<CancellationToken>());
        await _hub.Received(1).WatchAsync("1", Arg.Any<CancellationToken>());
        _gaps.ShouldBe(0);
    }

    [Fact]
    public async Task A_connection_that_is_there_is_not_started_again()
    {
        _hub.IsDisconnected.Returns(false);
        _hub.WatchAsync("1", Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException("no")), Task.CompletedTask);

        await using LiveWatch watch = Watch();
        await watch.BeginAsync();
        await UntilAsync(() => _gaps == 1);

        await _hub.DidNotReceiveWithAnyArgs().StartAsync(TestContext.Current.CancellationToken);
        await _hub.Received(2).WatchAsync("1", Arg.Any<CancellationToken>());
    }

    /// <summary>It tries at once, then after 2 seconds: twice in the first second.</summary>
    [Fact]
    public async Task It_waits_between_tries_and_stops_when_it_is_closed()
    {
        _hub.StartAsync(Arg.Any<CancellationToken>()).Returns(_ => _context.Later(false).ContinueWith(_ => throw new HttpRequestException("away"), TaskScheduler.Default));
        LiveWatch watch = Watch();
        await _context.CheckAsync(() => watch.BeginAsync());
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        await _hub.Received(2).StartAsync(Arg.Any<CancellationToken>());

#pragma warning disable CA2012 // This call only tells the substitute what to do.
        _hub.DisposeAsync().Returns(_ => new ValueTask(_context.Later()));
#pragma warning restore CA2012
        await _context.CheckAsync(() => watch.DisposeAsync().AsTask());
        await Task.Delay(1500, TestContext.Current.CancellationToken);

        await _hub.Received(2).StartAsync(Arg.Any<CancellationToken>());
        await _hub.Received(1).DisposeAsync();
        _gaps.ShouldBe(0);
    }

    [Fact]
    public async Task Once_the_dashboard_is_back_it_tells_of_the_gap_once()
    {
        _hub.StartAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromException(new HttpRequestException("away")), _ => Task.FromException(new HttpRequestException("away")), _ => _context.Later());
        await using LiveWatch watch = Watch();

        await _context.CheckAsync(async () =>
        {
            await watch.BeginAsync().ConfigureAwait(false);
            await UntilAsync(() => _gaps > 0).ConfigureAwait(false);
        });
        await Task.Delay(2500, TestContext.Current.CancellationToken);

        _gaps.ShouldBe(1);
        await _hub.Received(3).StartAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_new_connection_asks_again_and_tells_of_the_gap()
    {
        _hub.WatchAsync("1", Arg.Any<CancellationToken>()).Returns(_ => _context.Later());

        await _context.CheckAsync(() => Watch().AskAgainAsync());

        await _hub.Received(1).WatchAsync("1", Arg.Any<CancellationToken>());
        _gaps.ShouldBe(1);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 2)]
    [InlineData(4, 8)]
    [InlineData(5, 10)]
    [InlineData(100, 10)]
    public void The_wait_grows_to_ten_seconds(int tries, int seconds) =>
        new Again().NextRetryDelay(new RetryContext { PreviousRetryCount = tries }).ShouldBe(TimeSpan.FromSeconds(seconds));

    [Fact]
    public async Task The_hub_says_whether_it_is_connected()
    {
        await using var dashboard = new ListeningDashboard();
        await dashboard.StartAsync();
        await using var hub = new SignalRHub(new HubConnectionBuilder().WithUrl(dashboard.Address + "/" + Core.LiveRun.HubPath).Build());
        hub.IsDisconnected.ShouldBeTrue();

        await hub.StartAsync(TestContext.Current.CancellationToken);

        hub.IsDisconnected.ShouldBeFalse();
        await Should.NotThrowAsync(() => hub.WatchAsync(null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_browser_gets_its_data_from_the_dashboard_it_came_from()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<NavigationManager>());
        services.AddPages(new Uri("https://host/base/"));
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        Assert.Multiple(
            () => scope.ServiceProvider.GetRequiredService<HttpClient>().BaseAddress.ShouldBe(new Uri("https://host/base/")),
            () => scope.ServiceProvider.GetRequiredService<IDashboardData>().ShouldBeOfType<HttpDashboardData>(),
            () => scope.ServiceProvider.GetRequiredService<ILiveFeed>().ShouldBeOfType<HubLiveFeed>(),
            () => scope.ServiceProvider.GetRequiredService<AdminKey>().Value.ShouldBe(""));
    }

    [Fact]
    public async Task The_browsers_client_reaches_the_network()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<NavigationManager>());
        services.AddPages(new Uri("http://127.0.0.1:1/"));
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        HttpClient http = scope.ServiceProvider.GetRequiredService<HttpClient>();

        await Should.ThrowAsync<HttpRequestException>(() => http.GetAsync(new Uri("health", UriKind.Relative), TestContext.Current.CancellationToken));
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        for (int i = 0; i < 400 && !done(); i++)
        {
            await Task.Delay(50).ConfigureAwait(false);
        }

        done().ShouldBeTrue();
    }
}

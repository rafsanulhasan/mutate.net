using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MutateNet.Core;

namespace MutateNet.Cli.Tests;

/// <summary>The connection to a dashboard's live hub, with a hub that listens on a real port.</summary>
public sealed class SignalRLiveConnectionTests : IAsyncLifetime
{
    private readonly ConcurrentQueue<string> _calls = [];
    private WebApplication _app = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Answers a run by its project's name.</summary>
    private sealed class Hub(ConcurrentQueue<string> calls) : Microsoft.AspNetCore.SignalR.Hub
    {
        [HubMethodName(LiveRun.Start)]
        public void StartRun(LiveRunStart start)
        {
            calls.Enqueue($"{Context.GetHttpContext()!.Request.Headers["X-Api-Key"]} {Context.Features.Get<IHttpTransportFeature>()!.TransportType} {start.Project}");
            switch (start.Project)
            {
                case "refused":
                    throw new HubException("no HubException: here.");
                case "broken":
                    throw new InvalidOperationException("secret");
            }
        }
    }

    public async ValueTask InitializeAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSignalR();
        builder.Services.AddSingleton(_calls);
        _app = builder.Build();
        _app.UseWebSockets();
        _app.MapHub<Hub>("/" + LiveRun.HubPath);
        await _app.StartAsync(Token);
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    /// <summary>As the tool makes it.</summary>
    private ILiveConnection Connection(LiveTransport transport) => new CliHost().LiveConnection(_app.Urls.Single() + "/", "key", transport);

    private static LiveRunStart Start(string project) => new("1", project, "main", null, "1", DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData(nameof(LiveTransport.Auto), "WebSockets")]
    [InlineData(nameof(LiveTransport.WebSocket), "WebSockets")]
    [InlineData(nameof(LiveTransport.Http), "ServerSentEvents")]
    public async Task It_calls_the_hub_with_the_key_over_the_transport_asked_for(string transport, string used)
    {
        await using ILiveConnection connection = Connection(Enum.Parse<LiveTransport>(transport));
        bool before = connection.IsConnected;

        await Should.NotThrowAsync(() => connection.ConnectAsync(Token));
        await Should.NotThrowAsync(() => connection.SendAsync(LiveRun.Start, Start("app"), Token));

        Assert.Multiple(
            () => (before, connection.IsConnected).ShouldBe((false, true)),
            () => _calls.ShouldBe([$"key {used} app"]));
    }

    [Fact]
    public void Http_is_what_a_proxy_without_websockets_lets_through() => Assert.Multiple(
        () => SignalRLiveConnection.Transports(LiveTransport.Auto).ShouldBe(HttpTransportType.WebSockets | HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling),
        () => SignalRLiveConnection.Transports(LiveTransport.WebSocket).ShouldBe(HttpTransportType.WebSockets),
        () => SignalRLiveConnection.Transports(LiveTransport.Http).ShouldBe(HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling));

    [Theory]
    [InlineData("refused", "no HubException: here.")]
    [InlineData("broken", "An unexpected error occurred invoking 'StartRun' on the server.")]
    public async Task A_refusal_says_why(string project, string reason)
    {
        await using ILiveConnection connection = Connection(LiveTransport.Auto);
        await connection.ConnectAsync(Token);

        (await Should.ThrowAsync<LiveRefusedException>(() => connection.SendAsync(LiveRun.Start, Start(project), Token))).Message.ShouldBe(reason);
    }
}

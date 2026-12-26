using System.Net;
using System.Text;
using Microsoft.AspNetCore.Components;
using MutateNet.Testing;

namespace MutateNet.Dashboard.Tests;

/// <summary>What the pages in the browser wait for does not go back to the context of its caller. The server has none.</summary>
public sealed class CallersContextTests
{
    private readonly CallersContext _context = new();

    [Fact]
    public async Task News_from_the_hub()
    {
        await using var dashboard = new ListeningDashboard();
        await dashboard.StartAsync();
        var feed = new HubLiveFeed(new Browser(_context, null, dashboard.Address + "/"));

        IAsyncDisposable watch = await _context.CheckAsync(() => feed.WatchAsync(null, _ => Task.CompletedTask, () => Task.CompletedTask));

        await _context.CheckAsync(() => watch.DisposeAsync().AsTask());
    }

    [Fact]
    public async Task The_pages_data_over_http()
    {
        using var http = new HttpClient(new Answers(_context, "null")) { BaseAddress = new Uri("https://host/") };
        var data = new HttpDashboardData(http);

        await _context.CheckAsync(data.HomeAsync);
        await _context.CheckAsync(() => data.ProjectAsync("app", null));
        await _context.CheckAsync(data.LiveRunsAsync);
        await _context.CheckAsync(() => data.LiveRunAsync("1"));
        await _context.CheckAsync(() => data.ActAsync("key", "app", ProjectAction.Check));
    }

    [Fact]
    public async Task Leaving_for_the_sign_in_page()
    {
        using var leaving = new CancellationTokenSource();
        using var http = new HttpMessageInvoker(new SignInHandler(new Browser(_context, leaving)) { InnerHandler = new Answers(_context, null) });
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://host/api/live");

        await _context.ThrowsAsync<OperationCanceledException>(() => http.SendAsync(request, leaving.Token));
    }

    /// <summary>Answers with a text, or that a sign-in is needed, after a moment.</summary>
    private sealed class Answers(CallersContext context, string? text) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(text is null ? HttpStatusCode.Unauthorized : HttpStatusCode.OK) { Content = new StringContent(text ?? "", Encoding.UTF8, "application/json") };
            if (text is null)
            {
                response.Headers.WwwAuthenticate.Add(new(SignInHandler.Challenge));
            }

            return context.Later(response);
        }
    }

    /// <summary>A browser that has left the page a moment after it is told to.</summary>
    private sealed class Browser : NavigationManager
    {
        private readonly CallersContext _context;
        private readonly CancellationTokenSource? _leaving;

        public Browser(CallersContext context, CancellationTokenSource? leaving, string root = "https://host/")
        {
            (_context, _leaving) = (context, leaving);
            Initialize(root, root + "live");
        }

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            _leaving!.CancelAfter(50);
            _context.Enter();
        }
    }
}

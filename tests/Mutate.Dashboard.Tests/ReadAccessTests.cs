using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MutateNet.Core;

namespace MutateNet.Dashboard.Tests;

/// <summary>Who may read, once a read key is set.</summary>
public sealed class ReadAccessTests
{
    private const string ReadKey = "read-secret";
    private const string AdminKey = "admin-secret";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Task<TestDashboard> StartAsync(params (string Name, string Value)[] options) =>
        TestDashboard.StartAsync(options: [("Dashboard:ReadKeys:0", ApiKeyValidator.HashForConfig(ReadKey)), ("Dashboard:AdminKeys", AdminKey), .. options]);

    private static async Task<HttpResponseMessage> SendAsync(TestDashboard dashboard, HttpMethod method, string path, string? key = null, string? accept = null, string? cookie = null, HttpContent? content = null, string? site = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        foreach ((string name, string? value) in new[] { (DashboardApp.ApiKeyHeader, key), ("Accept", accept), ("Cookie", cookie), ("Sec-Fetch-Site", site) })
        {
            if (value is not null)
            {
                request.Headers.Add(name, value);
            }
        }

        return await dashboard.Client.SendAsync(request, Token);
    }

    private static Task<HttpResponseMessage> SignInAsync(TestDashboard dashboard, string key, string returnTo = "", string? site = null) =>
        SendAsync(dashboard, HttpMethod.Post, "/sign-in", content: new FormUrlEncodedContent([new("key", key), new("return", returnTo)]), site: site);

    private static string Cookie(HttpResponseMessage response) => Assert.Single(response.Headers.GetValues("Set-Cookie"));

    [Theory]
    [InlineData(ReadAccess.ReadPolicy)]
    [InlineData(ReadAccess.HubPolicy)]
    public async Task What_is_neither_a_request_nor_a_call_of_a_hub_may_not_read(string policy)
    {
        await using TestDashboard dashboard = await StartAsync();
        IAuthorizationService authorization = dashboard.App.Services.GetRequiredService<IAuthorizationService>();

        (await authorization.AuthorizeAsync(new ClaimsPrincipal(), "something else", policy)).Succeeded.ShouldBeFalse();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/live")]
    [InlineData("/live/1")]
    [InlineData("/add")]
    [InlineData("/projects/app")]
    [InlineData("/reports/app/main")]
    [InlineData("/report-html/app/main")]
    [InlineData("/api/reports/app/main")]
    [InlineData("/api/history/app/main")]
    [InlineData("/api/projects")]
    [InlineData("/api/versions/app")]
    [InlineData("/api/badges/app/main")]
    [InlineData("/api/sources")]
    [InlineData("/api/live")]
    [InlineData("/api/live/1")]
    [InlineData("/api/pages/home")]
    [InlineData("/api/pages/project?project=app")]
    [InlineData("/api/pages/report?project=app&version=main")]
    [InlineData("/nothing/here")]
    public async Task Reading_needs_a_key(string path)
    {
        await using TestDashboard dashboard = await StartAsync();
        await dashboard.UploadAsync("app/main", TestDashboard.Report(1, 1));
        dashboard.App.Services.GetRequiredService<LiveRuns>().Start(new LiveRunStart("1", "app", "main", null, "1.0.0", DateTimeOffset.UtcNow), "a");

        foreach (string? key in new[] { null, "", "wrong", TestDashboard.ProjectKey })
        {
            using HttpResponseMessage refused = await SendAsync(dashboard, HttpMethod.Get, path, key);
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.Equal("ApiKey", Assert.Single(refused.Headers.WwwAuthenticate).Scheme);
            Assert.Equal("Reading this dashboard needs a key: send it in the X-Api-Key header, or sign in at /sign-in.",
                JsonElement.Parse(await refused.Content.ReadAsStringAsync(Token)).GetProperty("error").GetString());
        }

        using (HttpResponseMessage sent = await SendAsync(dashboard, HttpMethod.Get, path, accept: "text/html,*/*;q=0.8"))
        {
            Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
            Assert.Equal("/sign-in?return=" + Uri.EscapeDataString(path), sent.Headers.Location!.OriginalString);
        }

        HttpStatusCode found = path == "/nothing/here" ? HttpStatusCode.NotFound : HttpStatusCode.OK;
        foreach (string key in new[] { ReadKey, AdminKey, TestDashboard.GlobalKey })
        {
            using HttpResponseMessage response = await SendAsync(dashboard, HttpMethod.Get, path, key);
            Assert.Equal(found, response.StatusCode);
        }
    }

    [Fact]
    public async Task Only_these_addresses_are_open()
    {
        await using TestDashboard dashboard = await StartAsync();

        // What Blazor serves as files (the program, the styles) is open too; it is the same for every dashboard.
        Assert.Equal(["/health", "/api/reports/{**path}", "/sign-in", "/sign-in", "/sign-out"],
            dashboard.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(e => e.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is not null && e.Metadata.GetMetadata<Microsoft.AspNetCore.StaticAssets.StaticAssetDescriptor>() is null)
                .Select(e => e.RoutePattern.RawText)
                .Order(Comparer<string?>.Create((a, b) => Rank(a).CompareTo(Rank(b)))));
        Assert.Equal(HttpStatusCode.OK, (await dashboard.GetAsync("/health")).Status);
        Assert.Equal(HttpStatusCode.OK, (await dashboard.GetAsync("/app.css")).Status);

        static int Rank(string? path) => Array.IndexOf(["/health", "/api/reports/{**path}", "/sign-in", "/sign-out"], path);
    }

    [Fact]
    public async Task Uploads_need_only_their_own_key()
    {
        await using TestDashboard dashboard = await StartAsync();
        byte[] report = ReportUploadDocument.ToUtf8Bytes(TestDashboard.Report(1, 0), null);

        using HttpResponseMessage stored = await SendAsync(dashboard, HttpMethod.Put, "/api/reports/" + TestDashboard.KeyedProject + "/main", TestDashboard.ProjectKey, content: new ByteArrayContent(report));
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        using HttpResponseMessage refused = await SendAsync(dashboard, HttpMethod.Put, "/api/reports/app/main", ReadKey, content: new ByteArrayContent(report));
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    [Fact]
    public async Task A_read_key_changes_nothing()
    {
        await using TestDashboard dashboard = await StartAsync();

        Assert.Equal(401, (await dashboard.ActAsync(HttpMethod.Post, "/api/sources", """{ "folder": "/tmp" }""", ReadKey)).Status);
        Assert.Equal(401, (await dashboard.ActAsync(HttpMethod.Delete, "/api/sources/app", key: ReadKey)).Status);
        Assert.Equal(404, (await dashboard.ActAsync(HttpMethod.Delete, "/api/sources/app", key: AdminKey)).Status);
    }

    [Theory]
    [InlineData("true", HttpStatusCode.OK)]
    [InlineData("false", HttpStatusCode.Unauthorized)]
    public async Task Badges_can_stay_public(string setting, HttpStatusCode expected)
    {
        await using TestDashboard dashboard = await StartAsync(("Dashboard:PublicBadges", setting));

        Assert.Equal(expected, (await dashboard.GetAsync("/api/badges/app/main")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await dashboard.GetAsync("/api/projects")).Status);
    }

    [Theory]
    [InlineData(ReadKey)]
    [InlineData(" " + ReadKey + " ")]
    [InlineData(AdminKey)]
    [InlineData(TestDashboard.GlobalKey)]
    public async Task Signing_in_goes_on_to_the_page_and_is_remembered(string key)
    {
        await using TestDashboard dashboard = await StartAsync();

        using HttpResponseMessage response = await SignInAsync(dashboard, key, "/projects/github.com%2Facme%2Fapp?version=main");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/projects/github.com%2Facme%2Fapp?version=main", response.Headers.Location!.OriginalString);
        string cookie = Cookie(response);
        Assert.StartsWith("mutate-dashboard=", cookie, StringComparison.Ordinal);
        Assert.Contains("; expires=", cookie, StringComparison.Ordinal);
        Assert.EndsWith("; path=/; samesite=lax; httponly", cookie, StringComparison.Ordinal);
        using HttpResponseMessage page = await SendAsync(dashboard, HttpMethod.Get, "/", accept: "text/html", cookie: cookie.Split(';')[0]);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("Sign out", await page.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
        using HttpResponseMessage again = await SendAsync(dashboard, HttpMethod.Get, "/sign-in?return=/live", cookie: cookie.Split(';')[0]);
        Assert.Equal("/live", again.Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example/")]
    [InlineData("/\\evil.example/")]
    public async Task Signing_in_never_leaves_the_dashboard(string returnTo)
    {
        await using TestDashboard dashboard = await StartAsync();

        using HttpResponseMessage response = await SignInAsync(dashboard, ReadKey, returnTo);

        Assert.Equal("/", response.Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData("wrong", null)]
    [InlineData("", null)]
    [InlineData(TestDashboard.ProjectKey, null)]
    [InlineData(ReadKey, "cross-site")]
    public async Task Another_key_or_another_site_does_not_sign_in(string key, string? site)
    {
        await using TestDashboard dashboard = await StartAsync();

        using HttpResponseMessage response = await SignInAsync(dashboard, key, "/live?a=\"<b>", site);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        string html = await response.Content.ReadAsStringAsync(Token);
        Assert.Contains("role=\"alert\"", html, StringComparison.Ordinal);
        Assert.Contains("value=\"/live?a=&quot;&lt;b&gt;\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_sign_in_without_a_form_is_asked_again()
    {
        await using TestDashboard dashboard = await StartAsync();

        using HttpResponseMessage response = await SendAsync(dashboard, HttpMethod.Post, "/sign-in", content: new StringContent("key=" + ReadKey));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_page_asks_for_the_key_and_keeps_where_to_go()
    {
        await using TestDashboard dashboard = await StartAsync();

        (HttpStatusCode status, string html) = await dashboard.GetAsync("/sign-in?return=%2Flive");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.StartsWith("<!DOCTYPE html>", html, StringComparison.Ordinal);
        Assert.Contains("<form method=\"post\" action=\"sign-in\"", html, StringComparison.Ordinal);
        Assert.Contains("name=\"return\" value=\"/live\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("role=\"alert\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("same-origin", true)]
    [InlineData("cross-site", false)]
    public async Task Signing_out_forgets_the_browser_but_not_for_another_site(string? site, bool forgets)
    {
        await using TestDashboard dashboard = await StartAsync();
        using HttpResponseMessage signedIn = await SignInAsync(dashboard, ReadKey);

        using HttpResponseMessage response = await SendAsync(dashboard, HttpMethod.Post, "/sign-out", cookie: Cookie(signedIn).Split(';')[0], site: site);

        Assert.Equal("/", response.Headers.Location!.OriginalString);
        Assert.Equal(forgets, response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? cookies) && cookies.Single().StartsWith("mutate-dashboard=; expires=Thu, 01 Jan 1970", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Taking_a_key_out_of_the_settings_ends_its_sign_ins()
    {
        await using var dashboard = new ListeningDashboard { Settings = { ["Dashboard:ReadKeys"] = "one,two" } };
        await dashboard.StartAsync();
        using var client = new HttpClient();
        using var form = new FormUrlEncodedContent([new("key", "one")]);
        using HttpResponseMessage home = await client.PostAsync(dashboard.Address + "/sign-in", form, Token); // follows to the first page
        Assert.Equal("/", home.RequestMessage!.RequestUri!.AbsolutePath);
        await dashboard.RestartAsync();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(dashboard.Address + "/api/projects", Token)).StatusCode);

        dashboard.Settings["Dashboard:ReadKeys"] = "two";
        await dashboard.RestartAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(dashboard.Address + "/api/projects", Token)).StatusCode);
    }

    [Fact]
    public async Task Without_a_read_key_there_is_nothing_to_sign_in_to()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        using HttpResponseMessage get = await SendAsync(dashboard, HttpMethod.Get, "/sign-in?return=/live");
        Assert.Equal("/live", get.Headers.Location!.OriginalString);
        using HttpResponseMessage post = await SignInAsync(dashboard, TestDashboard.GlobalKey);
        Assert.Equal("/", post.Headers.Location!.OriginalString);
        Assert.False(post.Headers.Contains("Set-Cookie"));
        Assert.DoesNotContain("Sign out", (await dashboard.GetAsync("/")).Text, StringComparison.Ordinal);
    }

    private static HubConnection Hub(TestDashboard dashboard, string? key, string? cookie = null) =>
        new HubConnectionBuilder().WithUrl("http://localhost/" + LiveRun.HubPath, options =>
        {
            options.Transports = HttpTransportType.LongPolling;
            options.HttpMessageHandlerFactory = _ => dashboard.App.GetTestServer().CreateHandler();
            if (key is not null)
            {
                options.Headers[DashboardApp.ApiKeyHeader] = key;
            }

            if (cookie is not null)
            {
                options.Headers["Cookie"] = cookie;
            }
        }).Build();

    [Fact]
    public async Task Live_runs_are_watched_with_a_key_that_may_read()
    {
        await using TestDashboard dashboard = await StartAsync();

        await using HubConnection nobody = Hub(dashboard, null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Assert.ThrowsAsync<HttpRequestException>(() => nobody.StartAsync(Token))).StatusCode);

        // A run's key lets it send, and not watch.
        await using HubConnection run = Hub(dashboard, TestDashboard.ProjectKey);
        await run.StartAsync(Token);
        await run.InvokeAsync(LiveRun.Start, new LiveRunStart("1", TestDashboard.KeyedProject, "main", null, "1.0.0", DateTimeOffset.UtcNow), Token);
        Assert.Contains("user is unauthorized", (await Assert.ThrowsAsync<HubException>(() => run.InvokeAsync(LiveFeed.Watch, "1", Token))).Message, StringComparison.Ordinal);

        await using HubConnection reader = Hub(dashboard, ReadKey);
        await reader.StartAsync(Token);
        await reader.InvokeAsync(LiveFeed.Watch, "1", Token);
        Assert.Contains("upload key", (await Assert.ThrowsAsync<HubException>(() =>
            reader.InvokeAsync(LiveRun.Start, new LiveRunStart("2", "app", "main", null, "1.0.0", DateTimeOffset.UtcNow), Token))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_page_stops_watching_when_its_sign_in_expires()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(
            true,
            builder => builder.Services.PostConfigureAll<CookieAuthenticationOptions>(o => (o.ExpireTimeSpan, o.SlidingExpiration) = (TimeSpan.FromSeconds(3), false)),
            ("Dashboard:ReadKeys", ReadKey));
        string cookie = Cookie(await SignInAsync(dashboard, ReadKey)).Split(';')[0];
        await using HubConnection page = Hub(dashboard, null, cookie);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Closed += _ =>
        {
            closed.SetResult();
            return Task.CompletedTask;
        };
        await page.StartAsync(Token);
        await page.InvokeAsync(LiveFeed.Watch, null, Token);

        await Should.NotThrowAsync(() => closed.Task.WaitAsync(TimeSpan.FromSeconds(15), Token));
    }

    private sealed class Answers(HttpResponseMessage answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer);
    }

    private sealed class Browser : NavigationManager
    {
        public Browser(string root = "https://host/base/", string page = "projects/a%2Fb?version=main") => Initialize(root, root + page);

        public TaskCompletionSource<(string Address, bool Load)> Went { get; } = new();

        protected override void NavigateToCore(string uri, NavigationOptions options) => Went.SetResult((uri, options.ForceLoad));
    }

    [Fact]
    public async Task A_page_that_opens_while_the_dashboard_restarts_gets_the_news_once_it_is_back()
    {
        await using var dashboard = new ListeningDashboard();
        await dashboard.StartAsync();
        var feed = new HubLiveFeed(new Browser(dashboard.Address + "/", "live"));
        var back = new TaskCompletionSource();
        var news = new TaskCompletionSource<LiveRunNews>();
        Task<IAsyncDisposable> watching = null!;
        IAsyncDisposable closed = null!;

        await dashboard.RestartAsync(_ =>
        {
            // Nobody listens now.
            closed = feed.WatchAsync(null, _ => Task.CompletedTask, () => throw new InvalidOperationException("closed")).GetAwaiter().GetResult();
            watching = feed.WatchAsync(null, n => { news.TrySetResult(n); return Task.CompletedTask; }, () => { back.SetResult(); return Task.CompletedTask; });
            watching.GetAwaiter().GetResult();
        });
        await closed.DisposeAsync();

        await using IAsyncDisposable watch = await watching;
        await back.Task.WaitAsync(TimeSpan.FromSeconds(20), Token);
        dashboard.Services.GetRequiredService<LiveRuns>().Start(new LiveRunStart("1", "app", "main", null, "1.0.0", DateTimeOffset.UtcNow), "a");
        Assert.Equal("app", (await news.Task.WaitAsync(TimeSpan.FromSeconds(20), Token)).View.Run.Project);
    }

    [Fact]
    public async Task A_page_that_is_open_while_the_dashboard_restarts_gets_the_news_again()
    {
        await using var dashboard = new ListeningDashboard();
        await dashboard.StartAsync();
        var feed = new HubLiveFeed(new Browser(dashboard.Address + "/", "live"));
        bool stopped = false;
        var back = new TaskCompletionSource();
        var news = new TaskCompletionSource<LiveRunNews>();
        await using IAsyncDisposable watch = await feed.WatchAsync(null, n => { news.TrySetResult(n); return Task.CompletedTask; }, () =>
        {
            // The page may come back to the old dashboard first, while that one is still stopping.
            if (Volatile.Read(ref stopped))
            {
                back.TrySetResult();
            }

            return Task.CompletedTask;
        });

        await dashboard.RestartAsync(_ => Volatile.Write(ref stopped, true));

        // The page tries again after 0, 2, 4, 6, 8 and 10 seconds, and a busy machine needs seconds for each try.
        await back.Task.WaitAsync(TimeSpan.FromMinutes(2), Token);
        dashboard.Services.GetRequiredService<LiveRuns>().Start(new LiveRunStart("1", "app", "main", null, "1.0.0", DateTimeOffset.UtcNow), "a");
        (await news.Task.WaitAsync(TimeSpan.FromMinutes(1), Token)).View.Run.Project.ShouldBe("app");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "ApiKey", true)]
    [InlineData(HttpStatusCode.Unauthorized, "Basic", false)]
    [InlineData(HttpStatusCode.Unauthorized, null, false)]
    [InlineData(HttpStatusCode.OK, null, false)]
    public async Task A_page_in_the_browser_goes_to_the_sign_in_page_when_asked_to(HttpStatusCode status, string? challenge, bool leaves)
    {
        var content = new StringContent("");
        var answer = new HttpResponseMessage(status) { Content = content };
        if (challenge is not null)
        {
            answer.Headers.WwwAuthenticate.Add(new(challenge));
        }

        var browser = new Browser();
        using var client = new HttpClient(new SignInHandler(browser) { InnerHandler = new Answers(answer) });
        using var leaving = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Task<HttpResponseMessage> response = client.GetAsync("https://host/base/api/live", leaving.Token);

        if (leaves)
        {
            (await browser.Went.Task).ShouldBe(("sign-in?return=%2Fbase%2Fprojects%2Fa%252Fb%3Fversion%3Dmain", true));
            response.IsCompleted.ShouldBeFalse();
            await Should.ThrowAsync<ObjectDisposedException>(() => content.ReadAsStringAsync(Token)); // the answer is let go of
            await leaving.CancelAsync();
            await Should.ThrowAsync<OperationCanceledException>(() => response);
        }
        else
        {
            (await response).ShouldBeSameAs(answer);
            browser.Went.Task.IsCompleted.ShouldBeFalse();
        }
    }
}

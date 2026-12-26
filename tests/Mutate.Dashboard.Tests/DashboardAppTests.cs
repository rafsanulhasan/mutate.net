using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using MutateNet.Core;

namespace MutateNet.Dashboard.Tests;

/// <summary>Every answer of the API and the pages, and what the server does with odd requests.</summary>
public sealed class DashboardAppTests
{
    private const string PathHelp = "<project>/<version>, each URL-encoded as one segment, or ";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Error(string text) => JsonElement.Parse(text).GetProperty("error").GetString()!;

    private static string PathError(string prefix) => $"Give a project and a version: {prefix}{PathHelp}{prefix}github.com/<owner>/<repo>/<version>.";

    // A request as a server hands it over, where a test decides what the client library would not send.
    private static async Task<(int Status, string Text)> SendAsync(TestDashboard dashboard, string method, string path, string? rawTarget, Action<HttpContext>? configure = null)
    {
        HttpContext context = await dashboard.App.GetTestServer().SendAsync(c =>
        {
            c.Request.Method = method;
            c.Request.Scheme = "http";
            c.Request.Host = new HostString("localhost");
            c.Request.Path = new PathString(path);
            c.Features.Get<IHttpRequestFeature>()!.RawTarget = rawTarget!;
            c.Request.Headers[DashboardApp.ApiKeyHeader] = TestDashboard.GlobalKey;
            configure?.Invoke(c);
        }, Token);
        using var reader = new StreamReader(context.Response.Body);
        return (context.Response.StatusCode, await reader.ReadToEndAsync(Token));
    }

    [Fact]
    public async Task The_keys_of_open_pages_are_kept_beside_the_reports()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        Assert.Equal(200, (int)(await dashboard.GetAsync("/")).Status);

        string folder = Path.Combine(Path.GetDirectoryName(dashboard.Database)!, "keys");
        Assert.EndsWith(".xml", Assert.Single(Directory.GetFiles(folder)), StringComparison.Ordinal);
        Assert.Single(new KeyFolder(folder).GetAllElements());
        Assert.Empty(new KeyFolder(Path.Combine(folder, "none")).GetAllElements());
        var keys = new KeyFolder(Path.Combine(folder, "more"));
        keys.StoreElement(new XElement("old"), "one");
        keys.StoreElement(new XElement("new"), "one"); // takes its place
        File.WriteAllText(Path.Combine(folder, "more", "half.tmp"), "<ke");
        keys.GetAllElements().ShouldHaveSingleItem().Name.LocalName.ShouldBe("new");
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
        }
    }

    [Fact]
    public async Task These_are_the_addresses()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        Assert.Equal(
            ["/health", "/api/reports/{**path}", "/api/reports/{**path}", "/api/history/{**path}", "/api/projects", "/api/versions/{**path}", "/api/badges/{**path}", "/report-html/{**path}",
                "/api/sources", "/api/sources", "/api/sources/{**path}", "/api/checks/{**path}", "/api/runs/{**path}", "/api/live", "/api/live/{id}",
                "/api/pages/home", "/api/pages/project", "/api/pages/report"],
            dashboard.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.Cast<RouteEndpoint>()
                .Where(e => e.Metadata.GetMetadata<HubMetadata>() is null).Select(e => e.RoutePattern.RawText).Where(path => new[] { "/health", "/api/", "/report-html/" }.Any(p => path!.StartsWith(p, StringComparison.Ordinal))));
    }

    [Theory]
    [InlineData("1.0.0.0-preview6+abc123", "1.0.0-preview6")]
    [InlineData("1.2.3", "1.2.3")]
    public void Versions_are_shown_as_the_package_has_them(string informational, string shown) =>
        Assert.Equal(shown, DashboardApp.PackageVersion(informational));

    [Fact]
    public async Task What_it_does_is_logged()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        string database = $"Information: Reports are stored in {dashboard.Database}";
        const string Open = "Information: Reading needs no key: whoever can reach this dashboard can read all of it. Set Dashboard:ReadKeys to ask for one.";
        Assert.Equal([database, Open], dashboard.Logged);

        await dashboard.UploadAsync("app/main", TestDashboard.Report(1, 1));
        await dashboard.UploadAsync("app/main?module=core", TestDashboard.Report(1, 0));

        Assert.Equal(["core", ""], JsonElement.Parse((await dashboard.GetAsync("/api/versions/app")).Text).EnumerateArray().Select(v => v.GetProperty("module").GetString()));
        Assert.Equal([database, Open, "Information: Stored a report for app main : score 50", "Information: Stored a report for app main core: score 100"], dashboard.Logged);
    }

    [Fact]
    public async Task Without_keys_it_warns_at_the_start_and_refuses_uploads()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(withKeys: false);

        Assert.Equal(
            ["Warning: No API keys are configured (Dashboard:ApiKeys or Dashboard:ProjectApiKeys): uploads are refused until one is.", $"Information: Reports are stored in {dashboard.Database}"],
            dashboard.Logged.Take(2));
        (int status, string text) = await SendAsync(dashboard, "PUT", "/api/reports/app/main", null);
        Assert.Equal(401, status);
        Assert.Equal("This dashboard has no API keys configured, so it accepts no uploads. Set Dashboard:ApiKeys.", Error(text));
    }

    [Theory]
    [InlineData("/api/reports/")]
    [InlineData("/api/history/")]
    public async Task An_address_without_a_version_is_a_bad_request(string prefix)
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        (HttpStatusCode status, string text) = await dashboard.GetAsync(prefix + "app");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(PathError(prefix), Error(text));
        (status, text) = await dashboard.GetAsync(prefix + "app/main?module=" + new string('m', 513));
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("The module name is too long or has control characters.", Error(text));
    }

    [Fact]
    public async Task An_upload_to_an_address_without_a_version_is_a_bad_request()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        (int status, string text) = await SendAsync(dashboard, "PUT", "/api/reports/app", null);

        Assert.Equal(400, status);
        Assert.Equal(PathError("/api/reports/"), Error(text));
    }

    [Fact]
    public async Task A_missing_report_is_named()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        (HttpStatusCode status, string text) = await dashboard.GetAsync("/api/reports/app/main");
        Assert.Equal((HttpStatusCode.NotFound, "No report for app main."), (status, Error(text)));
        (status, text) = await dashboard.GetAsync("/api/reports/app/main?module=core");
        Assert.Equal((HttpStatusCode.NotFound, "No report for app main module core."), (status, Error(text)));
    }

    [Fact]
    public async Task An_empty_module_is_none()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        string core = await dashboard.UploadAsync("app/main?module=core", TestDashboard.Report(1, 0));

        Assert.Equal((HttpStatusCode.OK, core), await dashboard.GetAsync("/api/reports/app/main?module="));
    }

    [Theory]
    [InlineData("", 200)]
    [InlineData("?limit=0", 200)]
    [InlineData("?limit=-1", 200)]
    [InlineData("?limit=many", 200)]
    [InlineData("?limit=2", 2)]
    [InlineData("?limit=5000", 1000)]
    public async Task The_history_has_a_limit(string query, int expected)
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        await using (var connection = new SqliteConnection($"Data Source={dashboard.Database}"))
        {
            await connection.OpenAsync(Token);
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 1100)
                INSERT INTO reports (project, version, module, uploaded_at, total, killed, survived, timeout, no_coverage, compile_error, runtime_error, ignored, pending, tool_version, report)
                SELECT 'app', 'main', '', i, 1, 1, 0, 0, 0, 0, 0, 0, 0, '1.0.0', '{}' FROM n
                """;
            await command.ExecuteNonQueryAsync(Token);
        }

        Assert.Equal(expected, JsonElement.Parse((await dashboard.GetAsync("/api/history/app/main" + query)).Text).GetArrayLength());
    }

    [Fact]
    public async Task Versions_need_a_project()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        (HttpStatusCode status, string text) = await dashboard.GetAsync("/api/versions/");

        Assert.Equal((HttpStatusCode.BadRequest, "Give a project: /api/versions/<project>."), (status, Error(text)));
    }

    [Fact]
    public async Task A_badge_is_never_cached_and_is_unknown_for_a_wrong_address()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        using HttpResponseMessage response = await dashboard.Client.GetAsync("/api/badges/app", Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-cache, max-age=0", Assert.Single(response.Headers.GetValues("Cache-Control")));
        Assert.Equal(Badge.Svg(null, 80, 60), await response.Content.ReadAsStringAsync(Token));
    }

    [Theory]
    [InlineData("/projects/")]
    [InlineData("/projects/app")]
    [InlineData("/reports/app")]
    [InlineData("/reports/app/main")]
    [InlineData("/live/none")]
    [InlineData("/nothing")]
    public async Task Pages_that_do_not_exist_say_so(string address)
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        (HttpStatusCode status, string text) = await dashboard.GetAsync(address);

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Contains(">Not found</h1>", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "new")]
    [InlineData("?version=old", "old")]
    [InlineData("?version=older", "older")]
    [InlineData("?version=none", "new")]
    public async Task A_project_shows_the_version_asked_for_or_the_latest(string query, string shown)
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        await dashboard.UploadAsync("app/older", TestDashboard.Report(1, 0));
        await dashboard.UploadAsync("app/old", TestDashboard.Report(1, 0));
        await dashboard.UploadAsync("app/new", TestDashboard.Report(1, 0));

        string page = (await dashboard.GetAsync("/projects/app" + query)).Text;

        Assert.Contains($"[![Mutation score](http://localhost/api/badges/app/{shown})](http://localhost/reports/app/{shown})", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "/api/reports/a%2Fb/main", "a/b")]
    [InlineData("", "/api/reports/a%2Fb/main", "a/b")]
    [InlineData("http://localhost/api/reports/x/main", "/api/reports/a%2Fb/main", "a/b")]
    // The server has decoded %25 in the path, which would take the %2F after it for a slash.
    [InlineData("/api/reports/a%252Fb/main", "/api/reports/a%2Fb/main", "a%2Fb")]
    [InlineData("/base/api/reports/app/api/reports/main?module=?&x=/api/reports/", "/api/reports/app/api/reports/main", "app")]
    public async Task The_project_comes_from_the_address_as_it_was_sent(string? rawTarget, string path, string project)
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        (int status, string text) = await SendAsync(dashboard, "GET", path, rawTarget);

        Assert.Equal(404, status);
        Assert.Equal($"No report for {project} {(project == "app" ? "api/reports/main" : "main")}.", Error(text));
    }

    [Fact]
    public async Task An_upload_answers_with_the_address_of_its_report()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        byte[] report = ReportUploadDocument.ToUtf8Bytes(TestDashboard.Report(1, 3), null);

        (int status, string text) = await SendAsync(dashboard, "PUT", "/api/reports/app/main", null, c =>
        {
            c.Request.PathBase = "/base";
            c.Request.QueryString = new QueryString("?module=core");
            c.Request.Body = new MemoryStream(report);
        });

        Assert.Equal((200, """{"href":"http://localhost/base/reports/app/main?module=core","project":"app","version":"main","module":"core","score":25}"""), (status, text));
    }

    [Fact]
    public async Task A_body_that_is_not_a_report_is_a_bad_request()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        (int status, string text) = await SendAsync(dashboard, "PUT", "/api/reports/app/main", null, c => c.Request.Body = new MemoryStream("[]"u8.ToArray()));

        Assert.Equal((400, "The body is not a mutate.net report: A report must be a JSON object."), (status, Error(text)));
    }

    [Fact]
    public async Task A_wrong_key_is_refused_for_the_project()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        (int status, string text) = await SendAsync(dashboard, "PUT", "/api/reports/app/main", null, c => c.Request.Headers[DashboardApp.ApiKeyHeader] = "wrong");

        Assert.Equal((401, "Missing or invalid X-Api-Key header for app."), (status, Error(text)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_report_may_be_as_large_as_the_limit_and_the_server_is_told_so(bool announced)
    {
        byte[] report = ReportUploadDocument.ToUtf8Bytes(TestDashboard.Report(1, 0), null);
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:MaxReportBytes", report.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var serverLimit = new ServerLimit();

        (int status, _) = await SendAsync(dashboard, "PUT", "/api/reports/app/main", null, c =>
        {
            c.Features.Set<IHttpMaxRequestBodySizeFeature>(serverLimit);
            c.Request.ContentLength = announced ? report.Length : null;
            c.Request.Body = new Chunks(report, 100);
        });

        Assert.Equal(200, status);
        Assert.Equal(report.Length, serverLimit.MaxRequestBodySize);
    }

    [Fact]
    public async Task A_larger_report_is_refused()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:MaxReportBytes", "250"));
        async Task Refused(Action<HttpContext> configure)
        {
            (int status, string text) = await SendAsync(dashboard, "PUT", "/api/reports/app/main", null, configure);
            Assert.Equal((413, "A report may be at most 250 bytes."), (status, Error(text)));
        }

        // Announced: refused without reading it.
        await Refused(c =>
        {
            c.Request.ContentLength = 251;
            c.Request.Body = new Chunks([], 0, new InvalidOperationException("Nobody should read this."));
        });
        // Not announced: refused once more than the limit has arrived.
        await Refused(c => c.Request.Body = new Chunks(new byte[251], 100));
        // Or the server itself stops it.
        await Refused(c => c.Request.Body = new Chunks([], 0, new BadHttpRequestException("Too large.", StatusCodes.Status413PayloadTooLarge)));
    }

    [Fact]
    public async Task The_settings_file_must_exist_and_comes_after_the_other_files()
    {
        string file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, "{}", Token);
            WebApplicationBuilder builder = DashboardApp.CreateBuilder(["--settings", file]);

            Assert.Equal(file, ((IConfigurationBuilder)builder.Configuration).Sources.OfType<JsonConfigurationSource>().Last() is { } last ? last.FileProvider!.GetFileInfo(last.Path!).PhysicalPath : null);
        }
        finally
        {
            File.Delete(file);
        }

        Assert.Throws<FileNotFoundException>(() => DashboardApp.CreateBuilder(["--settings", file]));
        Assert.Equal("--settings needs a file.", Assert.Throws<ArgumentException>(() => DashboardApp.CreateBuilder(["--settings"])).Message);
    }

    [Fact]
    public void Without_a_settings_file_the_content_root_can_be_chosen()
    {
        string folder = Path.TrimEndingDirectorySeparator(Path.GetTempPath());

        Assert.Equal(folder, Path.TrimEndingDirectorySeparator(DashboardApp.CreateBuilder(["--contentRoot", folder]).Environment.ContentRootPath));
    }

    [Fact]
    public async Task With_a_settings_file_the_content_root_is_always_the_folder_of_the_program()
    {
        string file = Path.GetTempFileName();
        await File.WriteAllTextAsync(file, "{}", Token);

        string root = DashboardApp.CreateBuilder(["--settings", file, "--contentRoot", Path.GetTempPath()]).Environment.ContentRootPath;

        File.Delete(file);
        Assert.Equal(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), Path.TrimEndingDirectorySeparator(root));
    }

    [Fact]
    public async Task Arguments_and_a_builder_are_needed()
    {
        Assert.Equal("args", Assert.Throws<ArgumentNullException>(() => DashboardApp.CreateBuilder(null!)).ParamName);
        Assert.Equal("builder", (await Assert.ThrowsAsync<ArgumentNullException>(() => DashboardApp.BuildAsync(null!))).ParamName);
    }

    private sealed class ServerLimit : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;

        public long? MaxRequestBodySize { get; set; } = 1;
    }

    /// <summary>A body that arrives in parts, and then ends or fails.</summary>
    private sealed class Chunks(byte[] content, int size, Exception? error = null) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            error is not null ? throw error : base.ReadAsync(buffer[..Math.Min(size, buffer.Length)], cancellationToken);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/sign-in")]
    public async Task Pages_find_their_files_below_the_address_of_the_dashboard(string page)
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:ReadKeys", "read"));

        (int status, string text) = await SendAsync(dashboard, "GET", page, null, c =>
        {
            c.Request.PathBase = "/base";
            if (page == "/sign-in")
            {
                c.Request.Headers.Remove(DashboardApp.ApiKeyHeader);
            }
        });

        Assert.Multiple(
            () => status.ShouldBe(200),
            () => text.ShouldMatch("<base href=\"/base/\" ?/?>"),
            () => text.ShouldMatch("<link rel=\"stylesheet\" href=\"app[^\"]*\\.css\" ?/?>"));
        if (page == "/")
        {
            text.ShouldMatch("<script src=\"_framework/blazor\\.web[^\"]*\\.js\"></script>");
        }
    }

    [Fact]
    public async Task With_a_read_key_it_does_not_say_that_all_can_read()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:ReadKeys", "read"));

        Assert.Multiple(
            () => dashboard.Logged.ShouldBe([$"Information: Reports are stored in {dashboard.Database}"]),
            () => dashboard.App.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.DataProtection.DataProtectionOptions>>().Value.ApplicationDiscriminator.ShouldBe("mutate-dashboard"));
    }

    [Theory]
    [InlineData("GET", "/report-html/app/main", 404, "No report for app main.")]
    [InlineData("GET", "/api/live/7", 404, "No live run 7.")]
    [InlineData("DELETE", "/api/sources/", 400, "Give a project: /api/sources/<project>.")]
    [InlineData("POST", "/api/checks/", 400, "Give a project: /api/checks/<project>.")]
    public async Task What_is_not_there_is_named(string method, string path, int expected, string message)
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        (int status, string text) = await SendAsync(dashboard, method, path, null);

        status.ShouldBe(expected);
        text.ShouldContain(JsonEncodedText.Encode(message).Value, Case.Insensitive);
    }

    [Fact]
    public async Task A_body_that_is_no_project_is_a_bad_request()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        ActionResult answer = await dashboard.ActAsync(HttpMethod.Post, "/api/sources", "{");

        Assert.Multiple(
            () => answer.Status.ShouldBe(400),
            () => answer.Error!.ShouldStartWith("The body is not a project: ", Case.Sensitive));
    }

    [Fact]
    public async Task An_address_that_was_rewritten_on_the_way_names_no_project()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        (int status, string text) = await SendAsync(dashboard, "GET", "/api/versions/app", "/x");

        Assert.Equal((400, "Give a project: /api/versions/<project>."), (status, Error(text)));
    }
}

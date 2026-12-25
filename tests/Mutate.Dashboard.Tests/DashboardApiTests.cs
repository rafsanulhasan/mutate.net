using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.Dashboard.Tests;

public sealed class DashboardApiTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static HttpRequestMessage Upload(string path, MutationReport report, string? key, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? sources = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, path)
        {
            Content = new ByteArrayContent(ReportUploadDocument.ToUtf8Bytes(report, sources)),
        };
        request.Content.Headers.ContentType = new("application/json");
        if (key is not null)
        {
            request.Headers.Add("X-Api-Key", key);
        }

        return request;
    }

    [Fact]
    public async Task Health_answers_ok()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        using HttpResponseMessage response = await dashboard.Client.GetAsync("/health", Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"ok\"", await response.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Upload_without_key_is_refused()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        using HttpRequestMessage request = Upload("/api/reports/github.com/acme/app/main", TestDashboard.Report(3, 1), key: null);
        using HttpResponseMessage response = await dashboard.Client.SendAsync(request, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        using HttpResponseMessage latest = await dashboard.Client.GetAsync("/api/reports/github.com/acme/app/main", Token);
        Assert.Equal(HttpStatusCode.NotFound, latest.StatusCode);
    }

    [Fact]
    public async Task Upload_with_wrong_key_is_refused()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        using HttpRequestMessage request = Upload("/api/reports/github.com/acme/app/main", TestDashboard.Report(3, 1), key: "nope");
        using HttpResponseMessage response = await dashboard.Client.SendAsync(request, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Upload_is_refused_when_no_keys_are_configured()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(withKeys: false);
        using HttpRequestMessage request = Upload("/api/reports/github.com/acme/app/main", TestDashboard.Report(3, 1), key: "anything");
        using HttpResponseMessage response = await dashboard.Client.SendAsync(request, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Project_key_works_for_its_project_only()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        using HttpRequestMessage own = Upload($"/api/reports/{TestDashboard.KeyedProject}/main", TestDashboard.Report(1, 0), TestDashboard.ProjectKey);
        using HttpResponseMessage ownResponse = await dashboard.Client.SendAsync(own, Token);
        Assert.Equal(HttpStatusCode.OK, ownResponse.StatusCode);

        using HttpRequestMessage other = Upload("/api/reports/github.com/acme/other/main", TestDashboard.Report(1, 0), TestDashboard.ProjectKey);
        using HttpResponseMessage otherResponse = await dashboard.Client.SendAsync(other, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, otherResponse.StatusCode);
    }

    [Fact]
    public async Task Upload_that_is_not_a_report_is_a_bad_request()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/reports/github.com/acme/app/main") { Content = new StringContent("{\"hello\":1}", Encoding.UTF8, "application/json") };
        request.Headers.Add("X-Api-Key", TestDashboard.GlobalKey);
        using HttpResponseMessage response = await dashboard.Client.SendAsync(request, Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Get_latest_returns_the_last_upload()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        foreach ((int killed, int survived) in new[] { (1, 3), (3, 1) })
        {
            using HttpRequestMessage request = Upload("/api/reports/github.com/acme/app/main", TestDashboard.Report(killed, survived), TestDashboard.GlobalKey);
            using HttpResponseMessage response = await dashboard.Client.SendAsync(request, Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument answer = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
            Assert.Equal("http://localhost/reports/github.com%2Facme%2Fapp/main", answer.RootElement.GetProperty("href").GetString());
        }

        using HttpResponseMessage latest = await dashboard.Client.GetAsync("/api/reports/github.com/acme/app/main", Token);
        Assert.Equal(HttpStatusCode.OK, latest.StatusCode);
        Assert.Equal("application/json", latest.Content.Headers.ContentType?.MediaType);
        MutationReport? report = await MutationReport.ReadAsync(await latest.Content.ReadAsStreamAsync(Token), Token);
        Assert.NotNull(report);
        Assert.Equal(75.0, report.Score.Score);
    }

    [Fact]
    public async Task Encoded_project_and_version_with_slashes_round_trip()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        string path = $"/api/reports/{Uri.EscapeDataString("gitlab.example.com/group/sub/app")}/{Uri.EscapeDataString("feature/login")}";
        using HttpRequestMessage request = Upload(path, TestDashboard.Report(2, 2), TestDashboard.GlobalKey);
        using HttpResponseMessage response = await dashboard.Client.SendAsync(request, Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var versions = await dashboard.Client.GetFromJsonAsync<JsonElement>($"/api/versions/{Uri.EscapeDataString("gitlab.example.com/group/sub/app")}", Token);
        Assert.Equal("feature/login", versions[0].GetProperty("version").GetString());
        Assert.Equal(50.0, versions[0].GetProperty("score").GetDouble());
    }

    [Fact]
    public async Task History_lists_every_upload_oldest_first()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        foreach ((int killed, int survived) in new[] { (1, 3), (2, 2), (4, 0) })
        {
            using HttpRequestMessage request = Upload("/api/reports/github.com/acme/app/main", TestDashboard.Report(killed, survived), TestDashboard.GlobalKey);
            (await dashboard.Client.SendAsync(request, Token)).EnsureSuccessStatusCode();
        }

        using HttpRequestMessage other = Upload("/api/reports/github.com/acme/app/develop", TestDashboard.Report(0, 1), TestDashboard.GlobalKey);
        (await dashboard.Client.SendAsync(other, Token)).EnsureSuccessStatusCode();

        JsonElement history = await dashboard.Client.GetFromJsonAsync<JsonElement>("/api/history/github.com/acme/app/main", Token);
        Assert.Equal([25.0, 50.0, 100.0], history.EnumerateArray().Select(p => p.GetProperty("score").GetDouble()));

        JsonElement projects = await dashboard.Client.GetFromJsonAsync<JsonElement>("/api/projects", Token);
        Assert.Equal("github.com/acme/app", projects[0].GetProperty("project").GetString());
        Assert.Equal(2, projects[0].GetProperty("versions").GetInt32());
        Assert.Equal(4, projects[0].GetProperty("uploads").GetInt32());
    }

    [Theory]
    [InlineData(9, 1, "#4c1", "90.0%")]
    [InlineData(8, 2, "#4c1", "80.0%")]
    [InlineData(7, 3, "#fe7d37", "70.0%")]
    [InlineData(6, 4, "#fe7d37", "60.0%")]
    [InlineData(5, 5, "#e05d44", "50.0%")]
    public async Task Badge_is_coloured_by_the_thresholds(int killed, int survived, string color, string text)
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        using HttpRequestMessage request = Upload("/api/reports/github.com/acme/app/main", TestDashboard.Report(killed, survived), TestDashboard.GlobalKey);
        (await dashboard.Client.SendAsync(request, Token)).EnsureSuccessStatusCode();

        using HttpResponseMessage badge = await dashboard.Client.GetAsync("/api/badges/github.com/acme/app/main", Token);
        Assert.Equal("image/svg+xml", badge.Content.Headers.ContentType?.MediaType);
        string svg = await badge.Content.ReadAsStringAsync(Token);
        Assert.Contains($"fill=\"{color}\"", svg, StringComparison.Ordinal);
        Assert.Contains(text, svg, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Badge_is_unknown_without_a_report()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        using HttpResponseMessage badge = await dashboard.Client.GetAsync("/api/badges/github.com/acme/none/main", Token);
        Assert.Equal(HttpStatusCode.OK, badge.StatusCode);
        string svg = await badge.Content.ReadAsStringAsync(Token);
        Assert.Contains("unknown", svg, StringComparison.Ordinal);
        Assert.Contains("fill=\"#9f9f9f\"", svg, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Modules_are_kept_apart_and_merged_for_the_version()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        using HttpRequestMessage core = Upload("/api/reports/github.com/acme/app/main?module=core", TestDashboard.Report(4, 0, "/src/Core/Core.csproj"), TestDashboard.GlobalKey);
        (await dashboard.Client.SendAsync(core, Token)).EnsureSuccessStatusCode();
        using HttpRequestMessage web = Upload("/api/reports/github.com/acme/app/main?module=web", TestDashboard.Report(0, 4, "/src/Web/Web.csproj"), TestDashboard.GlobalKey);
        (await dashboard.Client.SendAsync(web, Token)).EnsureSuccessStatusCode();

        string coreBadge = await dashboard.Client.GetStringAsync("/api/badges/github.com/acme/app/main?module=core", Token);
        Assert.Contains("100.0%", coreBadge, StringComparison.Ordinal);
        string allBadge = await dashboard.Client.GetStringAsync("/api/badges/github.com/acme/app/main", Token);
        Assert.Contains("50.0%", allBadge, StringComparison.Ordinal);

        using HttpResponseMessage merged = await dashboard.Client.GetAsync("/api/reports/github.com/acme/app/main", Token);
        MutationReport? report = await MutationReport.ReadAsync(await merged.Content.ReadAsStreamAsync(Token), Token);
        Assert.NotNull(report);
        Assert.Equal(2, report.Projects.Count);
        Assert.Equal(8, report.Score.Total);
    }

    [Fact]
    public async Task Pages_show_projects_history_and_the_report_with_its_source()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        var sources = new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["/src/Calc/Calc.csproj"] = new Dictionary<string, string> { ["Calc.cs"] = "class Calc\n{\n    int Add(int a, int b) => a + b;\n}\n" },
        };
        using HttpRequestMessage request = Upload("/api/reports/github.com/acme/app/main", TestDashboard.Report(3, 1), TestDashboard.GlobalKey, sources);
        (await dashboard.Client.SendAsync(request, Token)).EnsureSuccessStatusCode();

        string home = await dashboard.Client.GetStringAsync("/", Token);
        Assert.Multiple(
            () => home.ShouldContain("github.com/acme/app", Case.Sensitive),
            () => home.ShouldContain("75.0%", Case.Sensitive));

        string project = await dashboard.Client.GetStringAsync("/projects/github.com%2Facme%2Fapp", Token);
        Assert.Multiple(
            () => project.ShouldContain("<svg class=\"chart\"", Case.Sensitive),
            () => project.ShouldContain("api/badges/github.com%2Facme%2Fapp/main", Case.Sensitive));

        string page = await dashboard.Client.GetStringAsync("/reports/github.com%2Facme%2Fapp/main", Token);
        page.ShouldContain("src=\"report-html/github.com%2Facme%2Fapp/main\"", Case.Sensitive);
        string report = await dashboard.Client.GetStringAsync("/report-html/github.com%2Facme%2Fapp/main", Token);
        (await dashboard.GetAsync("/report-html/app")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await dashboard.GetAsync("/report-html/app/none")).Status.ShouldBe(HttpStatusCode.NotFound);
        Assert.Multiple(
            () => report.ShouldContain("Mutation report", Case.Sensitive),
            () => report.ShouldContain("int Add(int a, int b) =&gt; a + b;", Case.Sensitive));

        using HttpResponseMessage missing = await dashboard.Client.GetAsync("/reports/github.com%2Facme%2Fapp/nope", Token);
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}

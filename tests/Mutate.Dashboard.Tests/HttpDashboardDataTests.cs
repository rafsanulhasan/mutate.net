using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MutateNet.Core;
using Shouldly;

namespace MutateNet.Dashboard.Tests;

/// <summary>What the pages in the browser ask the dashboard for.</summary>
public sealed class HttpDashboardDataTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 24, 5, 6, 0, TimeSpan.Zero);

    private readonly List<string> _asked = [];

    private HttpDashboardData Data(string answer, HttpStatusCode status = HttpStatusCode.OK) =>
        new(new HttpClient(new Answers(_asked, status, answer)) { BaseAddress = new Uri("https://host/base/") });

    [Theory]
    [InlineData(ProjectAction.Check, "POST /base/api/checks/a%2Fb key")]
    [InlineData(ProjectAction.Run, "POST /base/api/runs/a%2Fb key")]
    [InlineData(ProjectAction.Remove, "DELETE /base/api/sources/a%2Fb key")]
    [InlineData(ProjectAction.RemoveWithReports, "DELETE /base/api/sources/a%2Fb?reports=true key")]
    public async Task Each_action_has_an_address(ProjectAction action, string asked)
    {
        ActionResult result = await Data("""{ "status": 200, "project": "a/b" }""").ActAsync("key", "a/b", action);

        Assert.Multiple(
            () => result.ShouldBe(new ActionResult(200, "a/b", null)),
            () => _asked.ShouldBe([asked]));
    }

    [Fact]
    public async Task A_project_is_sent_as_json()
    {
        ActionResult result = await Data("""{ "status": 400, "error": "No." }""", HttpStatusCode.BadRequest).AddAsync("key", new NewProject("app", "/srv/app", null, null, null, null));

        Assert.Multiple(
            () => result.ShouldBe(new ActionResult(400, null, "No.")),
            () => _asked.ShouldBe(["""POST /base/api/sources key {"name":"app","folder":"/srv/app","repository":null,"branch":null,"directory":null,"arguments":null}"""]));
    }

    [Theory]
    [InlineData("<html>")]
    [InlineData(null)]
    [InlineData("too late")]
    public async Task Without_an_answer_it_says_so(string? answer)
    {
        ActionResult result = null!;

        await Should.NotThrowAsync(async () => result = await Data(answer!).ActAsync("key", "app", ProjectAction.Check));

        Assert.Multiple(
            () => (result.Status, result.Project).ShouldBe((0, null)),
            () => result.Error!.ShouldStartWith("The dashboard did not answer: "));
    }

    [Theory]
    [InlineData(null, "GET /base/api/pages/report?project=a%2Fb&version=main ")]
    [InlineData("core", "GET /base/api/pages/report?project=a%2Fb&version=main&module=core ")]
    public async Task A_report_is_asked_for_with_its_module(string? module, string asked)
    {
        ReportData? report = await Data("""{ "uploadedAt": "2026-12-24T05:06:00Z", "score": 75, "modules": ["core"] }""").ReportAsync("a/b", "main", module);

        Assert.Multiple(
            () => report!.Score.ShouldBe(75),
            () => report!.Modules.ShouldBe(["core"]),
            () => _asked.ShouldBe([asked]));
    }

    [Fact]
    public async Task A_run_that_is_not_there_is_null() =>
        (await Data("""{ "error": "No live run 1." }""", HttpStatusCode.NotFound).LiveRunAsync("1")).ShouldBeNull();

    [Fact]
    public async Task Each_page_asks_for_its_own_data()
    {
        var info = new DashboardInfo("1.0.0", 80, 60, true, true);
        var run = new LiveRunView(new LiveRunStart("a/b", "app", "main", null, "1.0.0", s_now), LiveState.Running, "testing", 1, 4, LiveCounts.None, null, s_now);

        await Assert.MultipleAsync(
            async () => (await Answered(new HomeData(info, [], [], [run]), PagesJsonContext.Default.HomeData).HomeAsync()).Live.ShouldBe([run]),
            async () => (await Answered(new ProjectData(info, [], "v/1", [], null, []), PagesJsonContext.Default.ProjectData).ProjectAsync("a/b", "v/1")).Selected.ShouldBe("v/1"),
            async () => (await Answered<IReadOnlyList<LiveRunView>>([run], PagesJsonContext.Default.IReadOnlyListLiveRunView).LiveRunsAsync()).ShouldBe([run]),
            async () => (await Answered(new LiveRunDetails(run, []), PagesJsonContext.Default.LiveRunDetails).LiveRunAsync("a/b"))!.View.ShouldBe(run));

        _asked.ShouldBe(["GET /base/api/pages/home ", "GET /base/api/pages/project?project=a%2Fb&version=v%2F1 ", "GET /base/api/live ", "GET /base/api/live/a%2Fb "]);
    }

    private HttpDashboardData Answered<T>(T answer, JsonTypeInfo<T> type) => Data(JsonSerializer.Serialize(answer, type));

    private sealed class Answers(List<string> asked, HttpStatusCode status, string? answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string key = request.Headers.TryGetValues("X-Api-Key", out IEnumerable<string>? keys) ? keys.Single() : "";
            asked.Add($"{request.Method} {request.RequestUri!.PathAndQuery} {key}" + (request.Content is null ? "" : " " + await request.Content.ReadAsStringAsync(cancellationToken)));
            return answer is null
                ? throw new HttpRequestException("no network")
                : answer == "too late" ? throw new TaskCanceledException("no answer in time")
                : new HttpResponseMessage(status) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}

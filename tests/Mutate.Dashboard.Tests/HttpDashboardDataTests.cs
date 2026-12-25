using System.Net;
using System.Text;

namespace MutateNet.Dashboard.Tests;

/// <summary>What the pages in the browser ask the dashboard for.</summary>
public sealed class HttpDashboardDataTests
{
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

        Assert.Equal(new ActionResult(200, "a/b", null), result);
        Assert.Equal(asked, Assert.Single(_asked));
    }

    [Fact]
    public async Task A_project_is_sent_as_json()
    {
        ActionResult result = await Data("""{ "status": 400, "error": "No." }""", HttpStatusCode.BadRequest).AddAsync("key", new NewProject("app", "/srv/app", null, null, null, null));

        Assert.Equal(new ActionResult(400, null, "No."), result);
        Assert.Equal("""POST /base/api/sources key {"name":"app","folder":"/srv/app","repository":null,"branch":null,"directory":null,"arguments":null}""", Assert.Single(_asked));
    }

    [Theory]
    [InlineData("<html>")]
    [InlineData(null)]
    [InlineData("too late")]
    public async Task Without_an_answer_it_says_so(string? answer)
    {
        ActionResult result = await Data(answer!).ActAsync("key", "app", ProjectAction.Check);

        Assert.Equal((0, null), (result.Status, result.Project));
        Assert.StartsWith("The dashboard did not answer: ", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "GET /base/api/pages/report?project=a%2Fb&version=main ")]
    [InlineData("core", "GET /base/api/pages/report?project=a%2Fb&version=main&module=core ")]
    public async Task A_report_is_asked_for_with_its_module(string? module, string asked)
    {
        ReportData? report = await Data("""{ "uploadedAt": "2026-12-24T05:06:00Z", "score": 75, "modules": ["core"] }""").ReportAsync("a/b", "main", module);

        Assert.Equal((75, "core"), (report!.Score, Assert.Single(report.Modules)));
        Assert.Equal(asked, Assert.Single(_asked));
    }

    [Fact]
    public async Task A_run_that_is_not_there_is_null() => Assert.Null(await Data("", HttpStatusCode.NotFound).LiveRunAsync("1"));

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

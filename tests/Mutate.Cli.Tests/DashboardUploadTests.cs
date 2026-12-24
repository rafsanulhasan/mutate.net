using System.Net;
using System.Text.Json;
using MutateNet.Core;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>Where a report goes on a dashboard, and its upload, with a fake network.</summary>
public sealed class DashboardUploadTests : IDisposable
{
    private readonly CliSandbox _cli = new();
    private readonly FakeNetwork _network = new();

    public DashboardUploadTests() => _cli.Host = _cli.Host with { Http = () => new HttpClient(_network, disposeHandler: false) };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _network.Dispose();
        _cli.Dispose();
    }

    private static Func<string, string?> Env(params string[] variables) =>
        name => variables.FirstOrDefault(v => v.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..];

    private static Task<(DashboardTarget? Target, string? Problem)> ResolveAsync(
        string? baseUrl = "https://d", string? project = "p", string? version = "v", string? module = null, Func<string, string?>? environment = null, Func<string, string?>? git = null) =>
        DashboardReporter.ResolveAsync(baseUrl, project, version, module, environment ?? Env(), (args, _) => Task.FromResult(git?.Invoke(string.Join(' ', args))), Token);

    [Theory]
    [InlineData("git@github.com:acme/app.git", "github.com/acme/app")]
    [InlineData(" github.com:acme/app.GIT/ \n", "github.com/acme/app")]
    [InlineData("a@b@host:/x/", "host/x")]
    [InlineData("host:a:b", "host/a:b")]
    [InlineData("https://user:token@github.com:8443/acme/my%20app", "github.com/acme/my app")]
    [InlineData("ssh://git@gitlab.example.com:2222/group/sub/app.git", "gitlab.example.com/group/sub/app")]
    [InlineData("https://github.com/", null)]
    [InlineData("git@github.com:", null)]
    [InlineData(":path", null)]
    [InlineData("file:///srv/app", null)]
    [InlineData("../app", null)]
    [InlineData("://", null)]
    public void A_remote_becomes_host_and_path(string remote, string? project) => Assert.Equal(project, DashboardReporter.NormalizeRemote(remote));

    [Theory]
    [InlineData("github.com/acme/app", "GITHUB_REPOSITORY=acme/app")]
    [InlineData("github.com/acme/app", "GITHUB_REPOSITORY= acme/app ", "GITHUB_SERVER_URL=here", "CI_PROJECT_PATH=other")]
    [InlineData("ghe.example.com/acme/app", "GITHUB_REPOSITORY=acme/app", "GITHUB_SERVER_URL=https://ghe.example.com:8443")]
    [InlineData("gitlab.com/group/app", "CI_PROJECT_PATH=group/app", "BITBUCKET_REPO_FULL_NAME=other", "GITHUB_REPOSITORY= ")]
    [InlineData("gitlab.example.com/group/app", "CI_PROJECT_PATH=group/app", "CI_SERVER_HOST=gitlab.example.com")]
    [InlineData("bitbucket.org/acme/app", "BITBUCKET_REPO_FULL_NAME=acme/app", "BUILD_REPOSITORY_URI=https://other/x")]
    [InlineData("dev.azure.com/org/proj/_git/app", "BUILD_REPOSITORY_URI=https://org@dev.azure.com/org/proj/_git/app")]
    [InlineData(null)]
    public void The_project_comes_from_the_variables_of_each_CI(string? project, params string[] variables) =>
        Assert.Equal(project, DashboardReporter.ProjectFromEnvironment(Env(variables)));

    [Fact]
    public void The_version_comes_from_the_first_variable_there_is()
    {
        string[] order = ["GITHUB_HEAD_REF", "GITHUB_REF_NAME", "CI_MERGE_REQUEST_SOURCE_BRANCH_NAME", "CI_COMMIT_REF_NAME", "BITBUCKET_BRANCH", "BITBUCKET_TAG", "SYSTEM_PULLREQUEST_SOURCEBRANCH", "BUILD_SOURCEBRANCH"];
        for (int i = 0; i < order.Length; i++)
        {
            Assert.Equal($"v{i}", DashboardReporter.VersionFromEnvironment(Env([.. order.Select((name, j) => name + "=" + (j < i ? " " : $"v{j}"))])));
        }

        Assert.Null(DashboardReporter.VersionFromEnvironment(Env()));
    }

    [Theory]
    [InlineData("refs/heads/release/1.0", "release/1.0")]
    [InlineData("refs/tags/v2", "v2")]
    [InlineData("refs/pull/7/merge", "refs/pull/7/merge")]
    public void A_ref_is_shown_as_its_branch_or_tag(string reference, string version) =>
        Assert.Equal(version, DashboardReporter.VersionFromEnvironment(Env("BUILD_SOURCEBRANCH=" + reference)));

    [Fact]
    public async Task Given_values_come_before_the_environment_and_git()
    {
        Func<string, string?> environment = Env("MUTATE_DASHBOARD_URL=https://e", "GITHUB_REPOSITORY=e/e", "GITHUB_REF_NAME=e");
        Func<string, string?> git = command => command switch { "config --get remote.origin.url" => "git@g:g/g", "rev-parse --abbrev-ref HEAD" => "g", _ => "commit" };

        Assert.Equal((new DashboardTarget("https://d", "p", "v", "m"), null), await ResolveAsync(" https://d ", " p ", " v ", " m ", environment, git));
        Assert.Equal((new DashboardTarget("https://e", "github.com/e/e", "e", null), null), await ResolveAsync(" ", " ", " ", " ", environment, git));
        Assert.Equal((new DashboardTarget("http://d", "g/g/g", "g", null), null), await ResolveAsync("http://d", null, null, git: git));
    }

    [Fact]
    public async Task A_checkout_without_a_branch_is_its_commit()
    {
        (DashboardTarget? target, _) = await ResolveAsync(version: null, git: command => command switch { "rev-parse --abbrev-ref HEAD" => "HEAD", "rev-parse HEAD" => "0123abcd", _ => null });

        Assert.Equal("0123abcd", target!.Version);
    }

    [Theory]
    [InlineData(null, "p", "v", "no dashboard address: pass --dashboard-url, set dashboard.baseUrl in mutate.json or MUTATE_DASHBOARD_URL.")]
    [InlineData("ftp://d", "p", "v", "the dashboard address 'ftp://d' is not an http or https URL.")]
    [InlineData("d/x", "p", "v", "the dashboard address 'd/x' is not an http or https URL.")]
    [InlineData("https://d", null, "v", "no dashboard project: pass --dashboard-project or set dashboard.project in mutate.json (no CI variable or git remote to take it from).")]
    [InlineData("https://d", "p", null, "no dashboard version: pass --dashboard-version or set dashboard.version in mutate.json (no CI variable or git branch to take it from).")]
    public async Task What_is_missing_is_named(string? baseUrl, string? project, string? version, string problem)
    {
        Assert.Equal((null, problem), await ResolveAsync(baseUrl, project, version));
        Assert.Equal((null, problem), await ResolveAsync(baseUrl, project, version, git: _ => ""));
    }

    [Theory]
    [InlineData("https://d/mutate//", null, "https://d/mutate/api/reports/github.com%2Fa%2Fb/feature%2Fx")]
    [InlineData("https://d", "", "https://d/api/reports/github.com%2Fa%2Fb/feature%2Fx")]
    [InlineData("https://d", "core & lib", "https://d/api/reports/github.com%2Fa%2Fb/feature%2Fx?module=core%20%26%20lib")]
    public void Project_and_version_are_one_segment_each(string baseUrl, string? module, string address) =>
        Assert.Equal(address, new DashboardTarget(baseUrl, "github.com/a/b", "feature/x", module).ReportUri.AbsoluteUri);

    [Fact]
    public async Task An_upload_is_a_PUT_of_the_report_with_its_sources_and_the_key()
    {
        MutationReport report = Report(("Shop", [Mutant(1, MutantStatus.Killed), Mutant(2, file: "Gone.cs")]));
        _network.Answer = (HttpStatusCode.OK, """{ "href": "https://d/reports/1" }""");
        using var client = new HttpClient(_network, disposeHandler: false);

        string? href = await DashboardReporter.UploadAsync(client, new DashboardTarget("https://d", "p", "v", null), "key", report, (project, file) => file == "Shop.cs" ? project.Name + " source" : null, Token);

        Assert.Equal("https://d/reports/1", href);
        Assert.Equal(("PUT", "https://d/api/reports/p/v", "key", "application/json; charset=utf-8"), _network.Request);
        using JsonDocument body = JsonDocument.Parse(_network.Body);
        using JsonDocument expected = JsonDocument.Parse(ReportUploadDocument.ToUtf8Bytes(report, new Dictionary<string, IReadOnlyDictionary<string, string>> { [report.Projects[0].Path] = new Dictionary<string, string> { ["Shop.cs"] = "Shop source" } }));
        Assert.True(JsonElement.DeepEquals(expected.RootElement, body.RootElement));
        Assert.Contains("Shop source", _network.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "error": "no such key" }""", ": no such key")]
    [InlineData("""{ "error": 5 }""", """: { "error": 5 }""")]
    [InlineData("[1]", ": [1]")]
    [InlineData("<html>", ": <html>")]
    [InlineData("", "")]
    public async Task A_refused_upload_says_why(string body, string reason)
    {
        _network.Answer = (HttpStatusCode.Unauthorized, body);
        using var client = new HttpClient(_network, disposeHandler: false);

        var ex = await Assert.ThrowsAsync<DashboardUploadException>(() => DashboardReporter.UploadAsync(client, new DashboardTarget("https://d", "p", "v", null), "key", Report(), (_, _) => null, Token));

        Assert.Equal("the dashboard answered 401 Unauthorized" + reason, ex.Message);
    }

    [Theory]
    [InlineData(300, 300)]
    [InlineData(301, 300)]
    public async Task A_long_answer_is_cut(int length, int shown)
    {
        _network.Answer = (HttpStatusCode.BadGateway, new string('x', length));
        using var client = new HttpClient(_network, disposeHandler: false);

        var ex = await Assert.ThrowsAsync<DashboardUploadException>(() => DashboardReporter.UploadAsync(client, new DashboardTarget("https://d", "p", "v", null), "key", Report(), (_, _) => null, Token));

        Assert.Equal("the dashboard answered 502 Bad Gateway: " + new string('x', shown), ex.Message);
    }

    private async Task<(string Output, string Error)> UploadAsync(CancellationToken cancellationToken, string? baseUrl = "https://d")
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        await CliApp.UploadToDashboardAsync(baseUrl, "p", "v", null, _cli.Root, Report(), output, error, (_, _) => null, _cli.Host, cancellationToken);
        return (output.ToString().ReplaceLineEndings("\n"), error.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task The_run_prints_the_reports_address()
    {
        _cli.Variables[DashboardReporter.ApiKeyVariable] = " key ";
        _network.Answer = (HttpStatusCode.OK, """{ "href": "https://d/reports/1" }""");
        Assert.Equal(("Dashboard         https://d/reports/1\n", ""), await UploadAsync(Token));
        Assert.Equal("key", _network.Request.Key);

        _network.Answer = (HttpStatusCode.OK, "stored");
        Assert.Equal(("Dashboard         https://d/api/reports/p/v\n", ""), await UploadAsync(Token));
    }

    [Fact]
    public async Task An_upload_that_cannot_be_done_is_a_warning()
    {
        Assert.Equal(("", "warning: dashboard upload skipped: the dashboard address 'd' is not an http or https URL.\n"), await UploadAsync(Token, "d"));
        Assert.Equal(("", "warning: dashboard upload skipped: set MUTATE_DASHBOARD_API_KEY to the dashboard's API key.\n"), await UploadAsync(Token));

        _cli.Variables[DashboardReporter.ApiKeyVariable] = " ";
        Assert.Equal(("", "warning: dashboard upload skipped: set MUTATE_DASHBOARD_API_KEY to the dashboard's API key.\n"), await UploadAsync(Token));

        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";
        _network.Answer = (HttpStatusCode.Forbidden, "");
        Assert.Equal(("", "warning: dashboard upload to https://d for p v failed: the dashboard answered 403 Forbidden\n"), await UploadAsync(Token));
        foreach (Exception failure in (Exception[])[new HttpRequestException("broken"), new IOException("broken"), new TaskCanceledException("broken")])
        {
            _network.Failure = failure;
            Assert.Equal(("", "warning: dashboard upload to https://d for p v failed: broken\n"), await UploadAsync(Token));
        }
    }

    [Fact]
    public async Task Other_failures_and_Ctrl_C_are_no_warnings()
    {
        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";
        _network.Failure = new InvalidOperationException("a bug");
        await Assert.ThrowsAsync<InvalidOperationException>(() => UploadAsync(Token));

        using var cancelled = new CancellationTokenSource();
        _network.BeforeAnswer = cancelled.Cancel;
        _network.Failure = new TaskCanceledException("cancelled");
        await Assert.ThrowsAsync<TaskCanceledException>(() => UploadAsync(cancelled.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Options_come_before_the_config_in_every_kind_of_run(bool solution)
    {
        _cli.WriteShop();
        _cli.Write("Shop.slnx", """<Solution><Project Path="src/Shop/Shop.csproj" /><Project Path="tests/Shop.Tests/Shop.Tests.csproj" /></Solution>""");
        _cli.Host = _cli.Host with { BuildSolution = (_, _, _, _) => Task.FromResult((0, "")), BuiltTargetPath = (project, _, _) => Task.FromResult<string?>(CliSandbox.ApplicationOf(project)) };
        _cli.Variables[DashboardReporter.ApiKeyVariable] = "key";
        _cli.Write("mutate.json", """{ "reporters": ["json", "dashboard"], "dashboard": { "baseUrl": "https://c", "project": "cp", "version": "cv", "module": "cm" } }""");
        string[] target = solution ? ["--solution", "Shop.slnx"] : ["--project", "src/Shop/Shop.csproj"];

        (int exit, string output, string error) = await _cli.RunAsync(target);
        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("Dashboard         https://c/api/reports/cp/cv?module=cm\n", output, StringComparison.Ordinal);
        Assert.Contains("class Shop", _network.Body, StringComparison.Ordinal);

        (_, output, _) = await _cli.RunAsync([.. target, "--dashboard-url", "https://o", "--dashboard-project", "op", "--dashboard-version", "ov", "--dashboard-module", "om"]);
        Assert.Contains("Dashboard         https://o/api/reports/op/ov?module=om\n", output, StringComparison.Ordinal);

        _cli.Write("mutate.json", "{}");
        (_, output, error) = await _cli.RunAsync([.. target, "--reporter", "json,dashboard"]);
        Assert.Equal("warning: dashboard upload skipped: no dashboard address: pass --dashboard-url, set dashboard.baseUrl in mutate.json or MUTATE_DASHBOARD_URL.\n", error);
        Assert.DoesNotContain("Dashboard ", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Git_runs_in_the_given_folder()
    {
        _cli.Write("a.txt", "a");
        GitRepository.Commit(_cli.Root);
        GitRepository.Git(_cli.Root, "checkout", "-q", "-b", "feature/x");

        Assert.Equal("feature/x", await DashboardReporter.GitIn(_cli.Root)(["rev-parse", "--abbrev-ref", "HEAD"], Token));
        Assert.Null(await DashboardReporter.GitIn(_cli.Root)(["config", "--get", "remote.origin.url"], Token));
        Assert.Null(await DashboardReporter.GitIn(_cli.Root)(["rev-parse", "nope"], Token)); // prints the name and fails
        Assert.Null(await DashboardReporter.GitIn(_cli.Root)(["status", "--short"], Token));
        Assert.Null(await DashboardReporter.GitIn(_cli.PathOf("missing"))(["status"], Token));
    }

    [Fact]
    public void The_exception_has_the_usual_constructors()
    {
        var cause = new IOException();

        Assert.Equal("why", new DashboardUploadException("why").Message);
        Assert.Equal(("why", cause), (new DashboardUploadException("why", cause).Message, new DashboardUploadException("why", cause).InnerException));
        Assert.Null(new DashboardUploadException().InnerException);
    }

    /// <summary>Answers every request the same way and keeps the last one.</summary>
    private sealed class FakeNetwork : HttpMessageHandler
    {
        public (HttpStatusCode Status, string Body) Answer { get; set; } = (HttpStatusCode.OK, "");

        public Exception? Failure { get; set; }

        public Action? BeforeAnswer { get; set; }

        public (string Method, string Address, string Key, string? ContentType) Request { get; private set; }

        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = (request.Method.Method, request.RequestUri!.AbsoluteUri, request.Headers.GetValues("X-Api-Key").Single(), request.Content!.Headers.ContentType?.ToString());
            Body = await request.Content.ReadAsStringAsync(cancellationToken);
            BeforeAnswer?.Invoke();
            return Failure is not null ? throw Failure : new HttpResponseMessage(Answer.Status) { Content = new StringContent(Answer.Body) };
        }
    }
}

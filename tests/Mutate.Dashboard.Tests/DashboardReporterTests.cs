using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.Dashboard.Tests;

public sealed class DashboardReporterTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Func<string, string?> Env(params (string Name, string Value)[] variables) =>
        name => variables.FirstOrDefault(v => v.Name == name).Value;

    private static DashboardReporter.GitRunner Git(string? remote, string? branch, string? commit = null) => (args, _) =>
        Task.FromResult(string.Join(' ', args) switch
        {
            "config --get remote.origin.url" => remote,
            "rev-parse --abbrev-ref HEAD" => branch,
            "rev-parse HEAD" => commit,
            _ => null,
        });

    [Theory]
    [InlineData("git@github.com:acme/app.git", "github.com/acme/app")]
    [InlineData("https://github.com/acme/app.git", "github.com/acme/app")]
    [InlineData("https://user:token@github.com/acme/app", "github.com/acme/app")]
    [InlineData("ssh://git@gitlab.example.com:2222/group/sub/app.git", "gitlab.example.com/group/sub/app")]
    [InlineData("https://dev.azure.com/org/proj/_git/app", "dev.azure.com/org/proj/_git/app")]
    [InlineData("not a remote", null)]
    public void Normalizes_git_remotes(string remote, string? expected) =>
        Assert.Equal(expected, DashboardReporter.NormalizeRemote(remote));

    [Fact]
    public void Detects_GitHub_Actions()
    {
        Func<string, string?> push = Env(("GITHUB_REPOSITORY", "acme/app"), ("GITHUB_SERVER_URL", "https://github.com"), ("GITHUB_REF_NAME", "main"));
        Assert.Equal("github.com/acme/app", DashboardReporter.ProjectFromEnvironment(push));
        Assert.Equal("main", DashboardReporter.VersionFromEnvironment(push));

        // A pull request's ref name is "42/merge": the source branch is the useful version.
        Func<string, string?> pr = Env(("GITHUB_REPOSITORY", "acme/app"), ("GITHUB_REF_NAME", "42/merge"), ("GITHUB_HEAD_REF", "feature/login"));
        Assert.Equal("feature/login", DashboardReporter.VersionFromEnvironment(pr));
    }

    [Fact]
    public void Detects_GitLab_Azure_and_Bitbucket()
    {
        Func<string, string?> gitlab = Env(("CI_PROJECT_PATH", "group/app"), ("CI_SERVER_HOST", "gitlab.example.com"), ("CI_COMMIT_REF_NAME", "develop"));
        Assert.Equal("gitlab.example.com/group/app", DashboardReporter.ProjectFromEnvironment(gitlab));
        Assert.Equal("develop", DashboardReporter.VersionFromEnvironment(gitlab));

        Func<string, string?> azure = Env(("BUILD_REPOSITORY_URI", "https://org@dev.azure.com/org/proj/_git/app"), ("BUILD_SOURCEBRANCH", "refs/heads/release/1.0"));
        Assert.Equal("dev.azure.com/org/proj/_git/app", DashboardReporter.ProjectFromEnvironment(azure));
        Assert.Equal("release/1.0", DashboardReporter.VersionFromEnvironment(azure));

        Func<string, string?> bitbucket = Env(("BITBUCKET_REPO_FULL_NAME", "acme/app"), ("BITBUCKET_TAG", "v2.0.0"));
        Assert.Equal("bitbucket.org/acme/app", DashboardReporter.ProjectFromEnvironment(bitbucket));
        Assert.Equal("v2.0.0", DashboardReporter.VersionFromEnvironment(bitbucket));

        Assert.Null(DashboardReporter.ProjectFromEnvironment(Env()));
        Assert.Null(DashboardReporter.VersionFromEnvironment(Env()));
    }

    [Fact]
    public async Task Resolve_prefers_given_values_then_CI_then_git()
    {
        (DashboardTarget? given, _) = await DashboardReporter.ResolveAsync(
            "https://dash.example.com", "my/project", "v1", "core", Env(("GITHUB_REPOSITORY", "acme/app"), ("GITHUB_REF_NAME", "main")), Git("git@github.com:x/y.git", "z"), Token);
        Assert.Equal(new DashboardTarget("https://dash.example.com", "my/project", "v1", "core"), given);

        (DashboardTarget? ci, _) = await DashboardReporter.ResolveAsync(
            "https://dash.example.com", null, null, null, Env(("GITHUB_REPOSITORY", "acme/app"), ("GITHUB_REF_NAME", "main")), Git("git@github.com:x/y.git", "z"), Token);
        Assert.Equal(new DashboardTarget("https://dash.example.com", "github.com/acme/app", "main", null), ci);

        (DashboardTarget? git, _) = await DashboardReporter.ResolveAsync(
            null, null, null, null, Env((DashboardReporter.UrlVariable, "http://localhost:5000")), Git("git@github.com:x/y.git", "feature/z"), Token);
        Assert.Equal(new DashboardTarget("http://localhost:5000", "github.com/x/y", "feature/z", null), git);

        (DashboardTarget? detached, _) = await DashboardReporter.ResolveAsync(
            "http://localhost", null, null, null, Env(), Git("https://github.com/x/y", "HEAD", "0123abcd"), Token);
        Assert.Equal("0123abcd", detached?.Version);
    }

    [Fact]
    public async Task Resolve_explains_what_is_missing()
    {
        (DashboardTarget? noUrl, string? urlProblem) = await DashboardReporter.ResolveAsync(null, "p", "v", null, Env(), Git(null, null), Token);
        Assert.Null(noUrl);
        Assert.Contains("--dashboard-url", urlProblem, StringComparison.Ordinal);

        (DashboardTarget? noProject, string? projectProblem) = await DashboardReporter.ResolveAsync("http://localhost", null, "v", null, Env(), Git(null, null), Token);
        Assert.Null(noProject);
        Assert.Contains("--dashboard-project", projectProblem, StringComparison.Ordinal);

        (DashboardTarget? badUrl, string? badProblem) = await DashboardReporter.ResolveAsync("ftp://x", "p", "v", null, Env(), Git(null, null), Token);
        Assert.Null(badUrl);
        Assert.Contains("not an http", badProblem, StringComparison.Ordinal);
    }

    [Fact]
    public void Upload_address_encodes_project_and_version_as_one_segment_each()
    {
        var target = new DashboardTarget("https://dash.example.com/mutate/", "github.com/acme/app", "feature/login", "core lib");
        Assert.Equal("https://dash.example.com/mutate/api/reports/github.com%2Facme%2Fapp/feature%2Flogin?module=core%20lib", target.ReportUri.AbsoluteUri);
    }

    [Fact]
    public async Task Uploads_the_report_with_its_sources_to_the_dashboard()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        var target = new DashboardTarget("http://localhost", "github.com/acme/app", "feature/login", null);
        MutationReport report = TestDashboard.Report(3, 1);

        string? href = await DashboardReporter.UploadAsync(dashboard.Client, target, TestDashboard.GlobalKey, report, (_, file) => file == "Calc.cs" ? "class Calc { int Add(int a, int b) => a + b; }" : null, Token);
        Assert.Equal("http://localhost/reports/github.com%2Facme%2Fapp/feature%2Flogin", href);

        string page = await dashboard.Client.GetStringAsync("/reports/github.com%2Facme%2Fapp/feature%2Flogin", Token);
        Assert.Contains("class Calc { int Add(int a, int b) =&gt; a + b; }", page, StringComparison.Ordinal);
        string badge = await dashboard.Client.GetStringAsync("/api/badges/github.com/acme/app/feature/login", Token);
        Assert.Contains("75.0%", badge, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_upload_throws_with_the_dashboard_reason()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        var target = new DashboardTarget("http://localhost", "github.com/acme/app", "main", null);
        DashboardUploadException ex = await Assert.ThrowsAsync<DashboardUploadException>(() =>
            DashboardReporter.UploadAsync(dashboard.Client, target, "wrong", TestDashboard.Report(1, 0), (_, _) => null, Token));
        Assert.Contains("401", ex.Message, StringComparison.Ordinal);
        Assert.Contains("X-Api-Key", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_upload_is_only_a_warning()
    {
        string? saved = Environment.GetEnvironmentVariable(DashboardReporter.ApiKeyVariable);
        Environment.SetEnvironmentVariable(DashboardReporter.ApiKeyVariable, "key");
        try
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            // Port 1 on the loopback refuses connections.
            await CliApp.UploadToDashboardAsync("http://127.0.0.1:1", "p", "v", null, Path.GetTempPath(), TestDashboard.Report(1, 0), output, error, Token);
            Assert.StartsWith("warning: dashboard upload to http://127.0.0.1:1 for p v failed", error.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(DashboardReporter.ApiKeyVariable, saved);
        }
    }

    [Fact]
    public async Task Missing_key_skips_the_upload_with_a_warning()
    {
        string? saved = Environment.GetEnvironmentVariable(DashboardReporter.ApiKeyVariable);
        Environment.SetEnvironmentVariable(DashboardReporter.ApiKeyVariable, null);
        try
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            await CliApp.UploadToDashboardAsync("http://127.0.0.1:1", "p", "v", null, Path.GetTempPath(), TestDashboard.Report(1, 0), output, error, Token);
            Assert.Contains(DashboardReporter.ApiKeyVariable, error.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(DashboardReporter.ApiKeyVariable, saved);
        }
    }

    [Fact]
    public async Task Config_reads_the_dashboard_section()
    {
        string path = Path.Combine(Path.GetTempPath(), $"mutate-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, """{ "reporters": ["json", "dashboard"], "dashboard": { "baseUrl": "https://d", "project": "p", "version": "v", "module": "m" } }""", Token);
        try
        {
            MutateConfig config = await MutateConfig.ReadAsync(path, Token);
            Assert.Equal("https://d", config.Dashboard?.BaseUrl);
            Assert.Equal("p", config.Dashboard?.Project);
            Assert.Equal("v", config.Dashboard?.Version);
            Assert.Equal("m", config.Dashboard?.Module);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

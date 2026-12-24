using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Dashboard.Tests;

/// <summary>Projects that people add: the dashboard finds their reports, and runs their tests when it may.</summary>
public sealed class AddedProjectTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mutate-added-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        ProjectWorker.DeleteFolder(_folder);
        GC.SuppressFinalize(this);
    }

    private static string Json(string text) => JsonSerializer.Serialize(text);

    private void Write(string path, string text)
    {
        string file = Path.Combine(_folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private void WriteReport(string path, MutationReport report, DateTimeOffset? endedAt = null, string? sourcePath = null)
    {
        JsonNode json = JsonNode.Parse(ReportUploadDocument.ToUtf8Bytes(report, null))!;
        json["endedAt"] = endedAt ?? report.EndedAt;
        if (sourcePath is not null)
        {
            json["projects"]![0]!["files"]![0]!["path"] = sourcePath;
        }

        Write(path, json.ToJsonString());
    }

    private Task<ActionResult> AddFolderAsync(TestDashboard dashboard) => dashboard.ActAsync(HttpMethod.Post, "/api/sources", $$"""{ "folder": {{Json(_folder)}}, "name": "app" }""");

    private static string Git(string folder, params string[] arguments)
    {
        using Process git = Process.Start(new ProcessStartInfo("git", ["-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false", "-c", "init.defaultBranch=trunk", .. arguments]) { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true })!;
        string output = git.StandardOutput.ReadToEnd();
        string error = git.StandardError.ReadToEnd();
        git.WaitForExit();
        Assert.True(git.ExitCode == 0, error);
        return output.Trim();
    }

    [Fact]
    public async Task A_folder_shows_its_reports_with_their_source_and_takes_new_ones_when_asked()
    {
        WriteReport(".mutate/mutate-report.json", TestDashboard.Report(3, 1, "/home/ci/work/src/Calc/Calc.csproj"));
        WriteReport("services/Web/.mutate/mutate-report.json", TestDashboard.Report(1, 0, "Web.csproj"));
        WriteReport("node_modules/x/mutate-report.json", TestDashboard.Report(1, 0));
        WriteReport(".mutate/work/0/mutate-report.json", TestDashboard.Report(1, 0));
        Write("src/Calc/Calc.csproj", "<Project />");
        Write("src/Calc/Calc.cs", "class Calc; // the source");
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        Assert.Equal(new ActionResult(201, "app", null), await AddFolderAsync(dashboard));
        AddedProject added = await dashboard.SettledAsync("app");

        Assert.Equal((2, null, null), (added.Reports, added.Error, added.Commit));
        JsonElement versions = JsonElement.Parse((await dashboard.GetAsync("/api/versions/app")).Text);
        Assert.Equal(["local ", "local services/Web"], versions.EnumerateArray().Select(v => $"{v.GetProperty("version")} {v.GetProperty("module")}").Order());
        Assert.Contains("// the source", (await dashboard.GetAsync("/report-html/app/local")).Text, StringComparison.Ordinal);

        // The same report again is not another one; a newer one is.
        await dashboard.ActAsync(HttpMethod.Post, "/api/checks/app");
        await dashboard.SettledAsync("app");
        Assert.Equal(1, JsonElement.Parse((await dashboard.GetAsync("/api/history/app/local")).Text).EnumerateArray().Count(p => p.GetProperty("module").GetString() == ""));
        WriteReport(".mutate/mutate-report.json", TestDashboard.Report(4, 0), DateTimeOffset.UtcNow.AddSeconds(1));
        await dashboard.ActAsync(HttpMethod.Post, "/api/checks/app");
        await dashboard.SettledAsync("app");
        Assert.Contains("100.0%", (await dashboard.GetAsync("/api/badges/app/local")).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_that_cannot_be_used_are_named()
    {
        Write("a/mutate-report.json", "[]");
        WriteReport("b/mutate-report.json", TestDashboard.Report(1, 0), DateTimeOffset.UtcNow.AddYears(1));
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        await AddFolderAsync(dashboard);
        AddedProject added = await dashboard.SettledAsync("app");

        Assert.Equal(0, added.Reports);
        Assert.Contains("a/mutate-report.json: it is not a mutate.net report", added.Error, StringComparison.Ordinal);
        Assert.Contains("b/mutate-report.json: it ended at", added.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_report_cannot_show_files_outside_its_project()
    {
        string secret = Path.Combine(Path.GetTempPath(), $"secret-{Guid.NewGuid():N}.cs");
        await File.WriteAllTextAsync(secret, "top secret", Token);
        Write("Calc.csproj", "");
        bool links = true;
        try
        {
            File.CreateSymbolicLink(Path.Combine(_folder, "Link.cs"), secret);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            links = false; // Windows, without the right to make links.
        }

        string[] paths = [secret, "../" + Path.GetFileName(secret), .. links ? ["Link.cs"] : Array.Empty<string>()];
        for (int i = 0; i < paths.Length; i++)
        {
            Write($"{i}/Calc.csproj", "");
            WriteReport($"{i}/mutate-report.json", TestDashboard.Report(1, 0, "Calc.csproj"), sourcePath: paths[i]);
        }

        try
        {
            await using TestDashboard dashboard = await TestDashboard.StartAsync();
            await AddFolderAsync(dashboard);
            Assert.Equal(paths.Length, (await dashboard.SettledAsync("app")).Reports);
            for (int i = 0; i < paths.Length; i++)
            {
                (HttpStatusCode status, string text) = await dashboard.GetAsync($"/api/reports/app/local?module={i}");
                Assert.Equal(HttpStatusCode.OK, status);
                Assert.DoesNotContain("top secret", text, StringComparison.Ordinal);
            }
        }
        finally
        {
            File.Delete(secret);
        }
    }

    [Theory]
    [InlineData("sha1")]
    [InlineData("sha256")]
    public async Task A_repository_is_followed_from_commit_to_commit(string format)
    {
        Git(_folder, "init", "-q", "--object-format=" + format);
        Write("Calc.cs", "class One;");
        WriteReport("mutate-report.json", TestDashboard.Report(1, 1, "Calc.csproj"));
        Write("Calc.csproj", "");
        Git(_folder, "add", "-A");
        Git(_folder, "commit", "-q", "-m", "one");
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, b => b.Services.AddSingleton(new GitClient([], protocols: "file")));
        // Only the checks on the address keep "file" out.
        ProjectStore store = dashboard.App.Services.GetRequiredService<ProjectStore>();
        await store.AddAsync(new ProjectSource("app", ProjectKind.Repository, new Uri(_folder).AbsoluteUri, "", "", "", DateTimeOffset.UtcNow), Token);

        await dashboard.ActAsync(HttpMethod.Post, "/api/checks/app");
        AddedProject added = await dashboard.SettledAsync("app");

        Assert.Equal((null, 1, Git(_folder, "rev-parse", "HEAD")), (added.Error, added.Reports, added.Commit));
        Assert.Contains("class One;", (await dashboard.GetAsync("/api/reports/app/trunk")).Text, StringComparison.Ordinal);

        Write("Calc.cs", "class Two;");
        WriteReport("mutate-report.json", TestDashboard.Report(1, 0, "Calc.csproj"), DateTimeOffset.UtcNow.AddSeconds(1));
        Git(_folder, "commit", "-q", "-a", "-m", "two");
        await dashboard.ActAsync(HttpMethod.Post, "/api/checks/app");
        added = await dashboard.SettledAsync("app");

        Assert.Equal(Git(_folder, "rev-parse", "HEAD"), added.Commit);
        Assert.Contains("class Two;", (await dashboard.GetAsync("/api/reports/app/trunk")).Text, StringComparison.Ordinal);

        // Removed with its copy, but not its reports.
        string data = Path.Combine(Path.GetDirectoryName(dashboard.Database)!, "projects");
        Assert.Single(Directory.GetDirectories(data));
        Assert.Equal(200, (await dashboard.ActAsync(HttpMethod.Delete, "/api/sources/app")).Status);
        Assert.Empty(Directory.GetDirectories(data));
        Assert.Equal(HttpStatusCode.OK, (await dashboard.GetAsync("/api/reports/app/trunk")).Status);
    }

    [Fact]
    public async Task A_branch_or_tag_can_be_chosen_and_one_that_is_not_there_is_named()
    {
        Git(_folder, "init", "-q");
        Git(_folder, "commit", "-q", "--allow-empty", "-m", "one");
        Git(_folder, "tag", "v1");
        Git(_folder, "commit", "-q", "--allow-empty", "-m", "two");
        var git = new GitClient([], protocols: "file");
        string address = new Uri(_folder).AbsoluteUri, copy = Path.Combine(_folder, "copy");

        Assert.Equal(new Checkout(Git(_folder, "rev-parse", "v1"), "v1"), await git.UpdateAsync(address, "v1", copy, Token));
        Assert.Equal(new Checkout(Git(_folder, "rev-parse", "HEAD"), "trunk"), await git.UpdateAsync(address, "", copy, Token));
        Assert.Equal("The repository has no branch or tag 'v2'.", (await Assert.ThrowsAsync<ProjectException>(() => git.UpdateAsync(address, "v2", copy, Token))).Message);
        Assert.Contains("not allowed", (await Assert.ThrowsAsync<ProjectException>(() => new GitClient([]).UpdateAsync(address, "", copy, Token))).Message, StringComparison.Ordinal);
        Assert.Contains("no git program", (await Assert.ThrowsAsync<ProjectException>(() => new GitClient([], "no-such-git").UpdateAsync(address, "", copy, Token))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Tokens_go_to_git_in_variables_for_their_own_address_only()
    {
        Dictionary<string, string?> variables = new GitClient([new GitCredential("https://git.acme.example/", "me", "secret")]).Variables();

        Assert.Equal("2", variables["GIT_CONFIG_COUNT"]);
        Assert.Equal("http.https://git.acme.example/.extraHeader", variables["GIT_CONFIG_KEY_1"]);
        Assert.Equal("Authorization: Basic bWU6c2VjcmV0", variables["GIT_CONFIG_VALUE_1"]);
        Assert.Equal("0", variables["GIT_TERMINAL_PROMPT"]);
    }

    [Fact]
    public async Task A_version_is_the_branch_that_is_checked_out()
    {
        string inside = Directory.CreateDirectory(Path.Combine(_folder, "src", "App")).FullName;
        Git(_folder, "init", "-q");
        Git(_folder, "commit", "-q", "--allow-empty", "-m", "one");
        Git(_folder, "checkout", "-q", "-b", "feature/login");
        Assert.Equal("feature/login", FolderVersion.Of(inside));
        Git(_folder, "worktree", "add", "-q", "-b", "other", "tree");
        Assert.Equal("other", FolderVersion.Of(Path.Combine(_folder, "tree")));
        Git(_folder, "checkout", "-q", "--detach");
        Assert.Equal(Git(_folder, "rev-parse", "HEAD"), FolderVersion.Of(inside));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Only_an_admin_key_adds_and_changes_projects()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:AdminKeys", "admin"));

        Assert.Equal(401, (await AddFolderAsync(dashboard)).Status);
        Assert.Equal(201, (await dashboard.ActAsync(HttpMethod.Post, "/api/sources", $$"""{ "folder": {{Json(_folder)}}, "name": "app" }""", "admin")).Status);
        await dashboard.SettledAsync("app");
        Assert.Equal(409, (await dashboard.ActAsync(HttpMethod.Post, "/api/sources", $$"""{ "folder": {{Json(_folder)}}, "name": "app" }""", "admin")).Status);
        Assert.Equal(401, (await dashboard.ActAsync(HttpMethod.Post, "/api/checks/app")).Status);
        Assert.Equal(401, (await dashboard.ActAsync(HttpMethod.Delete, "/api/sources/app")).Status);
        Assert.Equal(404, (await dashboard.ActAsync(HttpMethod.Post, "/api/checks/none", key: "admin")).Status);
        Assert.Equal(400, (await dashboard.ActAsync(HttpMethod.Post, "/api/sources", "no", "admin")).Status);
    }

    [Fact]
    public async Task A_key_for_one_project_or_no_key_at_all_adds_nothing()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        Assert.Equal(401, (await dashboard.ActAsync(HttpMethod.Post, "/api/sources", "{}", TestDashboard.ProjectKey)).Status);
        await using TestDashboard open = await TestDashboard.StartAsync(withKeys: false);
        Assert.Contains("no keys configured", (await open.ActAsync(HttpMethod.Post, "/api/sources", "{}")).Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("yes")]
    public async Task Nothing_runs_unless_the_settings_turn_it_on(string? enabled)
    {
        using var mutate = new FakeCommand();
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, [("Dashboard:Runs:Command", mutate.FilePath), .. enabled is null ? Array.Empty<(string, string)>() : [("Dashboard:Runs:Enabled", enabled)]]);
        await AddFolderAsync(dashboard);
        await dashboard.SettledAsync("app");

        ActionResult result = await dashboard.ActAsync(HttpMethod.Post, "/api/runs/app");

        Assert.Equal((403, "This dashboard does not run mutation tests: its setting Runs:Enabled is off."), (result.Status, result.Error));
        Assert.Empty(mutate.Starts);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(3, null)]
    [InlineData(1, "The run failed with exit code 1.")]
    public async Task A_run_happens_in_the_folder_and_its_report_is_shown(int exitCode, string? error)
    {
        // It writes the report's text to <output>/fake.txt, so the report is put in place by its argument instead.
        string report = System.Text.Encoding.UTF8.GetString(ReportUploadDocument.ToUtf8Bytes(TestDashboard.Report(1, 3), null));
        using var mutate = new FakeCommand(new FakeAnswer { Output = "tested", Error = "warned", ExitCode = exitCode });
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Runs:Command", $"\"{mutate.FilePath}\" first"), ("Dashboard:Runs:Enabled", "true"));
        await dashboard.ActAsync(HttpMethod.Post, "/api/sources", $$"""{ "folder": {{Json(_folder)}}, "name": "app", "arguments": "--il \"a b\"" }""");
        await dashboard.SettledAsync("app");
        Assert.Equal(202, (await dashboard.ActAsync(HttpMethod.Post, "/api/runs/app")).Status);
        AddedProject added = await dashboard.SettledAsync("app");

        FakeCall call = Assert.Single(mutate.Calls);
        int output = Array.IndexOf(call.Arguments, "--output") + 1;
        Assert.Equal(["first", "run", "--il", "a b", "--reporter", "json", "--output", call.Arguments[output], "--dashboard-project", "app", "--dashboard-version", "local"], call.Arguments);
        Assert.Equal(Path.GetFileName(_folder), Path.GetFileName(call.Directory));
        Assert.DoesNotContain(call.Variables.Keys, k => k.StartsWith("Dashboard__", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("tested\nwarned", added.RunLog!.ReplaceLineEndings("\n"));
        // The fake wrote no report, which is a failure whatever its exit code.
        Assert.Equal(error ?? $"The run failed with exit code {exitCode}.", added.RunError);

        ReportImporter importer = dashboard.App.Services.GetRequiredService<ReportImporter>();
        await File.WriteAllTextAsync(Path.Combine(call.Arguments[output], ReportImporter.FileName), report, Token);
        Assert.True(await importer.ImportAsync("app", "local", "", _folder, Path.Combine(call.Arguments[output], ReportImporter.FileName), Token));
        Assert.Contains("25.0%", (await dashboard.GetAsync("/api/badges/app/local")).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_program_is_explained()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Runs:Command", "no-such-mutate"), ("Dashboard:Runs:Enabled", "true"));
        await AddFolderAsync(dashboard);
        await dashboard.SettledAsync("app");
        await dashboard.ActAsync(HttpMethod.Post, "/api/runs/app");

        Assert.Contains("no mutate.net on the PATH", (await dashboard.SettledAsync("app")).RunError, StringComparison.Ordinal);
    }

    [Fact]
    public void A_lent_key_is_good_for_its_project_until_it_is_taken_back()
    {
        var keys = new ApiKeyValidator(new DashboardOptions());
        string key = keys.Lend("app");

        Assert.True(keys.IsValid("app", key));
        Assert.False(keys.IsValid("other", key));
        Assert.False(keys.IsAdmin(key));
        keys.TakeBack(key);
        Assert.False(keys.IsValid("app", key));
    }
}

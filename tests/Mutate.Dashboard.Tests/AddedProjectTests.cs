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
    [InlineData(0, true, null)]
    [InlineData(3, true, null)]
    [InlineData(1, true, "The run failed with exit code 1.")]
    [InlineData(0, false, "The run wrote no report.")]
    public async Task A_run_happens_in_the_folder_and_its_report_is_shown(int exitCode, bool writes, string? error)
    {
        using var mutate = new FakeCommand(new FakeAnswer
        {
            Output = "tested",
            Error = "warned",
            ExitCode = exitCode,
            FolderArgument = writes ? "--output" : null,
            FileName = ReportImporter.FileName,
            FileText = System.Text.Encoding.UTF8.GetString(ReportUploadDocument.ToUtf8Bytes(TestDashboard.Report(1, 3), null)),
        });
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Runs:Command", $"\"{mutate.FilePath}\" first"), ("Dashboard:Runs:Enabled", "true"));
        await dashboard.ActAsync(HttpMethod.Post, "/api/sources", $$"""{ "folder": {{Json(_folder)}}, "name": "app", "arguments": "--il \"a b\"" }""");
        await dashboard.SettledAsync("app");
        Assert.Equal(202, (await dashboard.ActAsync(HttpMethod.Post, "/api/runs/app")).Status);
        AddedProject added = await dashboard.SettledAsync("app");

        FakeCall call = Assert.Single(mutate.Calls);
        int output = Array.IndexOf(call.Arguments, "--output") + 1;
        Assert.Equal(["first", "run", "--il", "a b", "--reporter", "json", "--output", call.Arguments[output], "--dashboard-project", "app", "--dashboard-version", "local"], call.Arguments);
        Assert.Equal(Path.GetFileName(_folder), Path.GetFileName(call.Directory));
        Assert.Equal("tested\nwarned", added.RunLog!.ReplaceLineEndings("\n"));
        Assert.Equal(error, added.RunError);
        Assert.Contains(error is null ? "25.0%" : "unknown", (await dashboard.GetAsync("/api/badges/app/local")).Text, StringComparison.Ordinal);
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
    public async Task Reports_that_are_too_large_or_held_by_another_program_are_named()
    {
        WriteReport("a/mutate-report.json", TestDashboard.Report(20, 0));
        WriteReport("b/mutate-report.json", TestDashboard.Report(1, 0));
        await using FileStream held = File.Open(Path.Combine(_folder, "b", "mutate-report.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:MaxReportBytes", "3000"));

        await AddFolderAsync(dashboard);
        AddedProject added = await dashboard.SettledAsync("app");

        Assert.Equal(0, added.Reports);
        Assert.Contains("a/mutate-report.json: it is larger than 3000 bytes.", added.Error, StringComparison.Ordinal);
        Assert.Contains("b/mutate-report.json: it cannot be read: ", added.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_source_file_that_cannot_be_read_is_left_out()
    {
        WriteReport("mutate-report.json", TestDashboard.Report(1, 0, "Calc.csproj"));
        Write("Calc.csproj", "");
        Write("Calc.cs", "class Calc; // the source");
        await using FileStream held = File.Open(Path.Combine(_folder, "Calc.cs"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        await AddFolderAsync(dashboard);

        AddedProject added = await dashboard.SettledAsync("app");
        Assert.Equal((1, null), (added.Reports, added.Error));
        Assert.DoesNotContain("// the source", (await dashboard.GetAsync("/api/reports/app/local")).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_folder_that_is_gone_has_no_reports()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        Assert.Equal((0, null), await dashboard.App.Services.GetRequiredService<ReportImporter>().ImportAllAsync("app", "main", _folder, Path.Combine(_folder, "gone"), Token));
    }

    [Theory]
    [InlineData("gone", "", "There is no folder * that the dashboard can read.")]
    [InlineData(".", "none", "There is no folder none in it.")]
    [InlineData(".", "a\0b", "There is no folder a\0b in it.")]
    [InlineData("/", "", "The dashboard's settings do not allow this folder any more.")]
    public async Task What_became_of_a_folder_is_said(string location, string directory, string message)
    {
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(location, _folder));
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Projects:Folders", _folder));
        await dashboard.App.Services.GetRequiredService<ProjectStore>().AddAsync(new ProjectSource("app", ProjectKind.Folder, folder, "", directory, "", DateTimeOffset.UtcNow), Token);

        await dashboard.ActAsync(HttpMethod.Post, "/api/checks/app");

        Assert.Equal(message.Replace("*", folder, StringComparison.Ordinal), (await dashboard.SettledAsync("app")).Error);
    }

    [Fact]
    public async Task A_project_that_breaks_the_check_is_logged_and_the_next_is_looked_at()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Projects:Folders", _folder));
        await dashboard.App.Services.GetRequiredService<ProjectStore>().AddAsync(new ProjectSource("bad", ProjectKind.Folder, "a\0b", "", "", "", DateTimeOffset.UtcNow), Token);

        await dashboard.ActAsync(HttpMethod.Post, "/api/checks/bad");
        await AddFolderAsync(dashboard);

        Assert.Null((await dashboard.SettledAsync("app")).Error);
        Assert.Contains(dashboard.Logged, l => l.StartsWith("Error: ", StringComparison.Ordinal) && l.Contains("bad", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{ "name": "app" }""")]
    [InlineData("""{ "folder": "/elsewhere", "name": "app" }""")]
    public async Task A_project_that_cannot_be_added_is_refused(string project)
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Projects:Folders", _folder));

        ActionResult result = await dashboard.ActAsync(HttpMethod.Post, "/api/sources", project);

        Assert.Equal((400, null), (result.Status, result.Project));
        Assert.NotEmpty(result.Error!);
    }

    [Fact]
    public async Task While_a_project_is_busy_nothing_else_happens_to_it()
    {
        using var mutate = new FakeCommand(new FakeAnswer { DelayMilliseconds = 3000 });
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Runs:Command", mutate.FilePath), ("Dashboard:Runs:Enabled", "true"));
        await AddFolderAsync(dashboard);
        await dashboard.SettledAsync("app");
        await dashboard.ActAsync(HttpMethod.Post, "/api/runs/app");

        ActionResult check = await dashboard.ActAsync(HttpMethod.Post, "/api/checks/app");
        ActionResult remove = await dashboard.ActAsync(HttpMethod.Delete, "/api/sources/app");

        Assert.Equal((409, 409), (check.Status, remove.Status));
        Assert.Matches(@"^app is busy \((waiting to run|running mutation tests)\)\. Try again when that is done\.$", remove.Error);
        await dashboard.SettledAsync("app");
        Assert.Equal(200, (await dashboard.ActAsync(HttpMethod.Delete, "/api/sources/app")).Status);
    }

    [Fact]
    public async Task A_project_goes_with_its_reports_when_asked()
    {
        WriteReport("mutate-report.json", TestDashboard.Report(1, 0));
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        await AddFolderAsync(dashboard);
        await dashboard.SettledAsync("app");
        await dashboard.UploadAsync("other/main", TestDashboard.Report(1, 0));

        Assert.Equal(200, (await dashboard.ActAsync(HttpMethod.Delete, "/api/sources/app?reports=true")).Status);

        Assert.Equal(HttpStatusCode.NotFound, (await dashboard.GetAsync("/api/reports/app/local")).Status);
        Assert.Equal(HttpStatusCode.OK, (await dashboard.GetAsync("/api/reports/other/main")).Status);
    }

    [Fact]
    public async Task Projects_are_looked_at_again_and_again()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, b => b.Services.AddSingleton<TimeProvider>(new Soon()));
        await AddFolderAsync(dashboard);
        await dashboard.SettledAsync("app");

        WriteReport("mutate-report.json", TestDashboard.Report(1, 0));

        for (int i = 0; i < 400 && (await dashboard.GetAsync("/api/reports/app/local")).Status != HttpStatusCode.OK; i++)
        {
            await Task.Delay(50, Token);
        }

        Assert.Equal(HttpStatusCode.OK, (await dashboard.GetAsync("/api/reports/app/local")).Status);
    }

    [Fact]
    public async Task Without_an_interval_projects_are_looked_at_once_when_the_dashboard_starts()
    {
        await using var dashboard = new ListeningDashboard();
        dashboard.Settings["Dashboard:Projects:CheckMinutes"] = "0";
        await dashboard.StartAsync();
        await dashboard.Services.GetRequiredService<ProjectStore>().AddAsync(new ProjectSource("app", ProjectKind.Folder, _folder, "", "", "", DateTimeOffset.UtcNow), Token);
        WriteReport("mutate-report.json", TestDashboard.Report(1, 0));

        await dashboard.RestartAsync();

        ProjectStore projects = dashboard.Services.GetRequiredService<ProjectStore>();
        for (int i = 0; i < 400 && (await projects.GetAsync("app", Token))!.State.CheckedAt is null; i++)
        {
            await Task.Delay(50, Token);
        }

        Assert.Equal(1, (await projects.GetAsync("app", Token))!.State.Reports);
    }

    [Fact]
    public async Task A_copy_is_kept_for_the_same_commit_and_made_again_for_another_kind_of_repository()
    {
        string first = Directory.CreateDirectory(Path.Combine(_folder, "first")).FullName, second = Directory.CreateDirectory(Path.Combine(_folder, "second")).FullName, copy = Path.Combine(_folder, "copy");
        foreach ((string folder, string format) in new[] { (first, "sha1"), (second, "sha256") })
        {
            Git(folder, "init", "-q", "--object-format=" + format);
            Git(folder, "commit", "-q", "--allow-empty", "-m", format);
        }

        var git = new GitClient([], protocols: "file");
        Checkout made = await git.UpdateAsync(new Uri(first).AbsoluteUri, "", copy, Token);
        await File.WriteAllTextAsync(Path.Combine(copy, "built.txt"), "", Token);
        Assert.Equal(made, await git.UpdateAsync(new Uri(first).AbsoluteUri, "", copy, Token));
        // Nothing was fetched or cleaned.
        Assert.True(File.Exists(Path.Combine(copy, "built.txt")));

        Assert.Equal(new Checkout(Git(second, "rev-parse", "HEAD"), "trunk"), await git.UpdateAsync(new Uri(second).AbsoluteUri, "", copy, Token));
        Assert.Equal("sha256", Git(copy, "rev-parse", "--show-object-format"));
    }

    [Fact]
    public void A_version_that_cannot_be_read_is_local()
    {
        Write(".git/HEAD", "ref: refs/heads/main");
        Assert.Equal("main", FolderVersion.Of(_folder));

        using FileStream held = File.Open(Path.Combine(_folder, ".git", "HEAD"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal("local", FolderVersion.Of(_folder));
    }

    [Fact]
    public async Task A_dashboard_whose_runs_are_off_starts_none()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        MutationRunner runner = dashboard.App.Services.GetRequiredService<MutationRunner>();

        InvalidOperationException off = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync(new ProjectSource("app", ProjectKind.Folder, _folder, "", "", "", DateTimeOffset.UtcNow), "main", _folder, Path.Combine(_folder, "out"), Token));

        Assert.Equal("Runs are off.", off.Message);
        Assert.False(Directory.Exists(Path.Combine(_folder, "out")));
    }

    [Fact]
    public void A_folder_that_is_not_there_need_not_be_deleted()
    {
        string gone = Path.Combine(_folder, "gone");

        ProjectWorker.DeleteFolder(gone);

        Assert.False(Directory.Exists(gone));
    }

    /// <summary>A clock whose timers are due soon.</summary>
    private sealed class Soon : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            System.CreateTimer(callback, state, TimeSpan.FromMilliseconds(100), period);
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

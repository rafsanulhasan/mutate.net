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
        store.Add(new ProjectSource("app", ProjectKind.Repository, new Uri(_folder).AbsoluteUri, "", "", "", DateTimeOffset.UtcNow));

        await dashboard.ActAsync(HttpMethod.Post, "/api/checks/app");
        AddedProject added = await dashboard.SettledAsync("app");

        (added.Error, added.Reports, added.Commit).ShouldBe((null, 1, Git(_folder, "rev-parse", "HEAD")));
        (await dashboard.GetAsync("/api/reports/app/trunk")).Text.ShouldContain("class One;", Case.Sensitive);

        string leftOver = Path.Combine(Directory.GetDirectories(Path.Combine(Path.GetDirectoryName(dashboard.Database)!, "projects")).ShouldHaveSingleItem(), "repository", "left.txt");
        await File.WriteAllTextAsync(leftOver, "", Token);
        Write("Calc.cs", "class Two;");
        WriteReport("mutate-report.json", TestDashboard.Report(1, 0, "Calc.csproj"), DateTimeOffset.UtcNow.AddSeconds(1));
        Git(_folder, "commit", "-q", "-a", "-m", "two");
        await dashboard.ActAsync(HttpMethod.Post, "/api/checks/app");
        added = await dashboard.SettledAsync("app");

        added.Commit.ShouldBe(Git(_folder, "rev-parse", "HEAD"));
        File.Exists(leftOver).ShouldBeFalse();
        (await dashboard.GetAsync("/api/reports/app/trunk")).Text.ShouldContain("class Two;", Case.Sensitive);

        // Removed with its copy, but not its reports.
        string data = Path.Combine(Path.GetDirectoryName(dashboard.Database)!, "projects");
        Directory.GetDirectories(data).ShouldHaveSingleItem();
        (await dashboard.ActAsync(HttpMethod.Delete, "/api/sources/app")).Status.ShouldBe(200);
        Directory.GetDirectories(data).ShouldBeEmpty();
        (await dashboard.GetAsync("/api/reports/app/trunk")).Status.ShouldBe(HttpStatusCode.OK);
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

    /// <summary>Git looks for a repository in the folders above when the copy's own is damaged.</summary>
    [Fact]
    public async Task A_damaged_copy_is_made_anew_and_the_repository_around_it_stays_as_it_is()
    {
        string origin = Path.Combine(_folder, "origin"), around = Path.Combine(_folder, "around"), copy = Path.Combine(around, "data", "copy");
        foreach (string repository in (string[])[origin, around])
        {
            Directory.CreateDirectory(repository);
            await File.WriteAllTextAsync(Path.Combine(repository, "file.txt"), "committed", Token);
            Git(repository, "init", "-q");
            Git(repository, "add", "-A");
            Git(repository, "commit", "-q", "-m", "one");
        }

        await File.WriteAllTextAsync(Path.Combine(around, "file.txt"), "changed", Token);
        await File.WriteAllTextAsync(Path.Combine(around, "new.txt"), "new", Token);
        Directory.CreateDirectory(Path.Combine(copy, ".git"));
        string head = Git(around, "rev-parse", "HEAD");

        Checkout made = await new GitClient([], protocols: "file").UpdateAsync(new Uri(origin).AbsoluteUri, "", copy, Token);

        Assert.Multiple(
            () => made.Commit.ShouldBe(Git(origin, "rev-parse", "HEAD")),
            () => File.ReadAllText(Path.Combine(copy, "file.txt")).ShouldBe("committed"),
            () => File.ReadAllText(Path.Combine(around, "file.txt")).ShouldBe("changed"),
            () => File.ReadAllText(Path.Combine(around, "new.txt")).ShouldBe("new"),
            () => Git(around, "rev-parse", "HEAD").ShouldBe(head));
    }

    [Fact]
    public void Tokens_go_to_git_in_variables_for_their_own_address_only()
    {
        Dictionary<string, string?> variables = new GitClient([new GitCredential("https://git.acme.example/", "me", "secret")]).Variables();

        Assert.Equal("2", variables["GIT_CONFIG_COUNT"]);
        Assert.Equal("http.https://git.acme.example/.extraHeader", variables["GIT_CONFIG_KEY_1"]);
        Assert.Equal("Authorization: Basic bWU6c2VjcmV0", variables["GIT_CONFIG_VALUE_1"]);
    }

    [Fact]
    public void Git_asks_nobody_and_is_not_confused_by_the_variables_of_the_dashboard()
    {
        const string Ssh = "GIT_SSH_COMMAND";
        string? before = Environment.GetEnvironmentVariable(Ssh);
        try
        {
            Environment.SetEnvironmentVariable(Ssh, null);
            Dictionary<string, string?> plain = new GitClient([]).Variables();
            Environment.SetEnvironmentVariable(Ssh, "ssh -i key");
            Dictionary<string, string?> own = new GitClient([]).Variables();

            Assert.Multiple(
                () => plain.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{v.Key}={v.Value ?? "(none)"}").ShouldBe([
                    "GCM_INTERACTIVE=never", "GIT_ALLOW_PROTOCOL=https:http:ssh", "GIT_ASKPASS=(none)", "GIT_CONFIG_COUNT=1", "GIT_CONFIG_KEY_0=core.longpaths", "GIT_CONFIG_VALUE_0=true",
                    "GIT_DIR=(none)", "GIT_INDEX_FILE=(none)", "GIT_LFS_SKIP_SMUDGE=1", "GIT_SSH_COMMAND=ssh -o BatchMode=yes", "GIT_TERMINAL_PROMPT=0", "GIT_WORK_TREE=(none)", "SSH_ASKPASS=(none)"]),
                () => own.ShouldNotContainKey(Ssh));
        }
        finally
        {
            Environment.SetEnvironmentVariable(Ssh, before);
        }
    }

    [Theory]
    [InlineData("", "HEAD")]
    [InlineData("v1", "refs/heads/v1 refs/tags/v1")]
    public async Task Git_is_asked_for_what_was_chosen(string branch, string asked)
    {
        using var git = new FakeCommand(new FakeAnswer());

        ProjectException none = await Should.ThrowAsync<ProjectException>(() => new GitClient([], git.FilePath).UpdateAsync("https://host/app", branch, _folder, Token));

        Assert.Multiple(
            () => none.Message.ShouldBe(branch.Length == 0 ? "The repository has no commits." : "The repository has no branch or tag 'v1'."),
            () => string.Join(' ', git.Calls.ShouldHaveSingleItem().Arguments).ShouldBe("ls-remote --symref -- https://host/app " + asked));
    }

    [Theory]
    [InlineData("", "main")]
    [InlineData("v1", "v1")]
    public async Task The_first_name_that_git_tells_counts(string branch, string version)
    {
        string commit = new('a', 40), copy = Path.Combine(_folder, "copy");
        Directory.CreateDirectory(Path.Combine(copy, ".git"));
        using var git = new FakeCommand(
            new FakeAnswer { WhenArgument = "ls-remote", Output = $"ref: refs/heads/main\tHEAD\r\n{commit}\tHEAD\r\nref: refs/heads/other\tHEAD\r\n" },
            new FakeAnswer { WhenArgument = "--show-object-format", Output = "sha1" },
            new FakeAnswer { WhenArgument = "--verify", Output = commit });

        (await new GitClient([], git.FilePath).UpdateAsync("https://host/app", branch, copy, Token)).ShouldBe(new Checkout(commit, version));
    }

    [Fact]
    public async Task A_copy_whose_commit_git_does_not_know_is_fetched()
    {
        string commit = new('a', 40), copy = Path.Combine(_folder, "copy");
        Directory.CreateDirectory(Path.Combine(copy, ".git"));
        using var git = new FakeCommand(
            new FakeAnswer { WhenArgument = "ls-remote", Output = $"{commit}\tHEAD\n" },
            new FakeAnswer { WhenArgument = "--show-object-format", Output = "sha1" },
            new FakeAnswer { WhenArgument = "--verify", Output = commit, ExitCode = 1 },
            new FakeAnswer());

        await new GitClient([], git.FilePath).UpdateAsync("https://host/app", "", copy, Token);

        git.Calls.Select(c => c.Arguments[0]).ShouldBe(["ls-remote", "rev-parse", "rev-parse", "fetch", "checkout", "clean", "rev-parse"]);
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

        Assert.Multiple(
            () => added.Reports.ShouldBe(0),
            () => added.Error!.ShouldContain("a/mutate-report.json: it is larger than 3000 bytes.", Case.Sensitive),
            () => added.Error!.ShouldContain("b/mutate-report.json: it cannot be read: ", Case.Sensitive));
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
        (added.Reports, added.Error).ShouldBe((1, null));
        (await dashboard.GetAsync("/api/reports/app/local")).Text.ShouldNotContain("// the source", Case.Sensitive);
    }

    [Fact]
    public async Task A_folder_that_is_gone_has_no_reports()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();

        (await dashboard.App.Services.GetRequiredService<ReportImporter>().ImportAllAsync("app", "main", _folder, Path.Combine(_folder, "gone"), Token)).ShouldBe((0, null));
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
        dashboard.App.Services.GetRequiredService<ProjectStore>().Add(new ProjectSource("app", ProjectKind.Folder, folder, "", directory, "", DateTimeOffset.UtcNow));

        await dashboard.ActAsync(HttpMethod.Post, "/api/checks/app");

        (await dashboard.SettledAsync("app")).Error.ShouldBe(message.Replace("*", folder, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_project_that_breaks_the_check_is_logged_and_the_next_is_looked_at()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Projects:Folders", _folder));
        dashboard.App.Services.GetRequiredService<ProjectStore>().Add(new ProjectSource("bad", ProjectKind.Folder, "a\0b", "", "", "", DateTimeOffset.UtcNow));

        await dashboard.ActAsync(HttpMethod.Post, "/api/checks/bad");
        await AddFolderAsync(dashboard);

        (await dashboard.SettledAsync("app")).Error.ShouldBeNull();
        dashboard.Logged.ShouldContain(l => l.StartsWith("Error: ", StringComparison.Ordinal) && l.Contains("bad", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{ "name": "app" }""")]
    [InlineData("""{ "folder": "/elsewhere", "name": "app" }""")]
    public async Task A_project_that_cannot_be_added_is_refused(string project)
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Projects:Folders", _folder));

        ActionResult result = await dashboard.ActAsync(HttpMethod.Post, "/api/sources", project);

        Assert.Multiple(
            () => (result.Status, result.Project).ShouldBe((400, null)),
            () => result.Error!.ShouldNotBeEmpty());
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

        Assert.Multiple(
            () => (check.Status, remove.Status).ShouldBe((409, 409)),
            () => remove.Error!.ShouldMatch(@"^app is busy \((waiting to run|running mutation tests)\)\. Try again when that is done\.$"));
        await dashboard.SettledAsync("app");
        (await dashboard.ActAsync(HttpMethod.Delete, "/api/sources/app")).Status.ShouldBe(200);
    }

    [Fact]
    public async Task A_project_goes_with_its_reports_when_asked()
    {
        WriteReport("mutate-report.json", TestDashboard.Report(1, 0));
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        await AddFolderAsync(dashboard);
        await dashboard.SettledAsync("app");
        await dashboard.UploadAsync("other/main", TestDashboard.Report(1, 0));

        (await dashboard.ActAsync(HttpMethod.Delete, "/api/sources/app?reports=true")).Status.ShouldBe(200);

        (await dashboard.GetAsync("/api/reports/app/local")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await dashboard.GetAsync("/api/reports/other/main")).Status.ShouldBe(HttpStatusCode.OK);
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

        (await dashboard.GetAsync("/api/reports/app/local")).Status.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Without_an_interval_projects_are_looked_at_once_when_the_dashboard_starts()
    {
        await using var dashboard = new ListeningDashboard();
        dashboard.Settings["Dashboard:Projects:CheckMinutes"] = "0";
        await dashboard.StartAsync();
        dashboard.Services.GetRequiredService<ProjectStore>().Add(new ProjectSource("app", ProjectKind.Folder, _folder, "", "", "", DateTimeOffset.UtcNow));
        WriteReport("mutate-report.json", TestDashboard.Report(1, 0));

        await dashboard.RestartAsync();

        ProjectStore projects = dashboard.Services.GetRequiredService<ProjectStore>();
        for (int i = 0; i < 400 && projects.Get("app")!.State.CheckedAt is null; i++)
        {
            await Task.Delay(50, Token);
        }

        projects.Get("app")!.State.Reports.ShouldBe(1);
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
        (await git.UpdateAsync(new Uri(first).AbsoluteUri, "", copy, Token)).ShouldBe(made);
        // Nothing was fetched or cleaned.
        File.Exists(Path.Combine(copy, "built.txt")).ShouldBeTrue();

        (await git.UpdateAsync(new Uri(second).AbsoluteUri, "", copy, Token)).ShouldBe(new Checkout(Git(second, "rev-parse", "HEAD"), "trunk"));
        Git(copy, "rev-parse", "--show-object-format").ShouldBe("sha256");
    }

    [Fact]
    public void A_version_that_cannot_be_read_is_local()
    {
        Write(".git/HEAD", "ref: refs/heads/main");
        FolderVersion.Of(_folder).ShouldBe("main");

        using FileStream held = File.Open(Path.Combine(_folder, ".git", "HEAD"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        FolderVersion.Of(_folder).ShouldBe("local");
    }

    [Fact]
    public async Task A_dashboard_whose_runs_are_off_starts_none()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        MutationRunner runner = dashboard.App.Services.GetRequiredService<MutationRunner>();

        InvalidOperationException off = await Should.ThrowAsync<InvalidOperationException>(() =>
            runner.RunAsync(new ProjectSource("app", ProjectKind.Folder, _folder, "", "", "", DateTimeOffset.UtcNow), "main", _folder, Path.Combine(_folder, "out"), Token));

        Assert.Multiple(
            () => off.Message.ShouldBe("Runs are off."),
            () => Directory.Exists(Path.Combine(_folder, "out")).ShouldBeFalse());
    }

    [Fact]
    public async Task A_repository_without_a_current_branch_is_shown_by_its_commit()
    {
        string commit = new('a', 40), copy = Path.Combine(_folder, "copy");
        Directory.CreateDirectory(Path.Combine(copy, ".git"));
        using var git = new FakeCommand(
            new FakeAnswer { WhenArgument = "ls-remote", Output = $"ref: refs/remotes/origin/main\tHEAD\n{commit}\tHEAD\n" },
            new FakeAnswer { WhenArgument = "--show-object-format", Output = "sha1" },
            new FakeAnswer { WhenArgument = "--verify", Output = commit + "\n" });

        (await new GitClient([], git.FilePath).UpdateAsync("https://host/app", "", copy, Token)).ShouldBe(new Checkout(commit, commit));
        git.Calls.Count.ShouldBe(3);
    }

    [Fact]
    public async Task A_copy_that_was_never_finished_is_filled()
    {
        Git(_folder, "init", "-q");
        Git(_folder, "commit", "-q", "--allow-empty", "-m", "one");
        string copy = Directory.CreateDirectory(Path.Combine(_folder, "copy")).FullName;
        Git(copy, "init", "-q");

        Checkout checkout = await new GitClient([], protocols: "file").UpdateAsync(new Uri(_folder).AbsoluteUri, "", copy, Token);

        Assert.Multiple(
            () => checkout.ShouldBe(new Checkout(Git(_folder, "rev-parse", "HEAD"), "trunk")),
            () => Git(copy, "rev-parse", "HEAD").ShouldBe(checkout.Commit));
    }

    [Theory]
    [InlineData("fatal: Authentication failed for 'https://host/app'", true)]
    [InlineData("fatal: could not read Username for 'https://host'", true)]
    [InlineData("fatal: the remote end hung up", false)]
    public async Task What_git_says_is_passed_on(string says, bool signIn)
    {
        using var git = new FakeCommand(new FakeAnswer { Error = says + "\n", ExitCode = 128 });

        ProjectException failed = await Should.ThrowAsync<ProjectException>(() => new GitClient([], git.FilePath).UpdateAsync("https://host/app", "", _folder, Token));

        Assert.Multiple(
            () => failed.Message.ShouldStartWith($"git ls-remote failed: {says}", Case.Sensitive),
            () => failed.Message.Contains("put a token in the dashboard's settings", StringComparison.Ordinal).ShouldBe(signIn));
    }

    [Theory]
    [InlineData(1000, "")]
    [InlineData(1001, "…")]
    public async Task Only_the_beginning_of_a_long_message_of_git_is_shown(int length, string end)
    {
        using var git = new FakeCommand(new FakeAnswer { Error = new string('x', length), ExitCode = 1 });

        ProjectException failed = await Should.ThrowAsync<ProjectException>(() => new GitClient([], git.FilePath).UpdateAsync("https://host/app", "", _folder, Token));

        failed.Message.ShouldBe($"git ls-remote failed: {new string('x', 1000)}{end}");
    }

    [Fact]
    public async Task Git_does_not_get_forever()
    {
        using var git = new FakeCommand(new FakeAnswer { DelayMilliseconds = 60_000 });
        var client = new GitClient([], git.FilePath) { LookLimit = TimeSpan.FromMinutes(0.01) };

        ProjectException failed = await Should.ThrowAsync<ProjectException>(() => client.UpdateAsync("https://host/app", "", _folder, Token));

        failed.Message.ShouldBe($"git ls-remote took longer than {0.01} minutes.");
    }

    [Theory]
    [InlineData(20_000, "")]
    [InlineData(20_001, "…")]
    public async Task Only_the_end_of_a_long_output_of_a_run_is_kept(int length, string start)
    {
        using var mutate = new FakeCommand(new FakeAnswer { Output = new string('x', length - 1) + "!" });
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Runs:Command", $"\"{mutate.FilePath}\""), ("Dashboard:Runs:Enabled", "true"));
        MutationRunner runner = dashboard.App.Services.GetRequiredService<MutationRunner>();

        RunOutcome outcome = await runner.RunAsync(new ProjectSource("app", ProjectKind.Folder, _folder, "", "", "", DateTimeOffset.UtcNow), "main", _folder, Path.Combine(_folder, "out"), Token);

        outcome.Log.ShouldBe(start + new string('x', 19_999) + "!");
    }

    [Fact]
    public async Task Without_a_command_in_the_settings_the_installed_program_is_looked_for()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        string[][] commands = [.. dashboard.App.Services.GetRequiredService<MutationRunner>().Commands()];

        Assert.Multiple(
            () => Assert.All(commands, c => c.ShouldHaveSingleItem()),
            () => commands.Take(2).Select(c => c[0]).ShouldBe(["dotnet-mutate", "mutate"]),
            () => commands[2][0].ShouldEndWith(Path.Combine(".dotnet", "tools", "dotnet-mutate"), Case.Sensitive),
            () => commands.Length.ShouldBe(3));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ref: refs/heads/a//b")]
    public void A_version_must_be_a_name(string head)
    {
        Write(".git/HEAD", head);

        FolderVersion.Of(_folder).ShouldBe(ReportPath.IsValidName("a//b") && head.Length > 0 ? "a//b" : "local");
    }

    [Fact]
    public async Task Copies_and_output_can_be_kept_elsewhere()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Projects:Data", _folder));
        dashboard.App.Services.GetRequiredService<DashboardOptions>().ProjectData.ShouldBe(_folder);
        await using TestDashboard beside = await TestDashboard.StartAsync();
        beside.App.Services.GetRequiredService<DashboardOptions>().ProjectData.ShouldBe(Path.Combine(Path.GetDirectoryName(beside.Database)!, "projects"));

        (await dashboard.ActAsync(HttpMethod.Post, "/api/sources", "null")).Status.ShouldBe(400);
    }

    [Fact]
    public void The_place_of_a_project_on_another_machine_is_found_by_its_end()
    {
        Write("src/App/App.csproj", "");

        Assert.Multiple(
            () => ReportImporter.ProjectFolder(_folder, "/home//ci/src/App/App.csproj").ShouldBe(Path.Combine(_folder, "src", "App")),
            () => ReportImporter.ProjectFolder(_folder, "/home/ci/Other.csproj/").ShouldBeNull());
    }

    [Fact]
    public void A_folder_that_is_not_there_need_not_be_deleted()
    {
        string gone = Path.Combine(_folder, "gone");

        ProjectWorker.DeleteFolder(gone);

        Directory.Exists(gone).ShouldBeFalse();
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

        key.ShouldMatch("^[0-9a-f]{48}$");
        Assert.True(keys.IsValid("app", key));
        Assert.False(keys.IsValid("other", key));
        Assert.False(keys.IsAdmin(key));
        keys.TakeBack(key);
        Assert.False(keys.IsValid("app", key));
    }
}

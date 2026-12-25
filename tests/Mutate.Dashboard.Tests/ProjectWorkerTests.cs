using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MutateNet.Core;
using MutateNet.Testing;
using NSubstitute;
using Shouldly;

namespace MutateNet.Dashboard.Tests;

/// <summary>What the dashboard does with one added project after the other.</summary>
public sealed class ProjectWorkerTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 25, 0, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Directory.CreateTempSubdirectory("mutate-worker-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        ProjectWorker.DeleteFolder(_folder);
    }

    private static ProjectSource Source(string name, string location = "/none", string directory = "") => new(name, ProjectKind.Folder, location, "", directory, "", s_now);

    private ProjectStore Store()
    {
        var store = new ProjectStore(Path.Combine(_folder, "dashboard.db"));
        store.Initialize();
        return store;
    }

    private ProjectWorker Worker(ProjectStore store, TimeSpan? interval = null)
    {
        var options = new DashboardOptions { ProjectData = Path.Combine(_folder, "projects"), CheckInterval = interval };
        IReportStore reports = Substitute.For<IReportStore>();
        return new ProjectWorker(
            store, new GitClient([]), new ReportImporter(reports, options, TimeProvider.System),
            new MutationRunner(options, new ApiKeyValidator(options), Substitute.For<IServer>()), options, TimeProvider.System, NullLogger<ProjectWorker>.Instance);
    }

    [Fact]
    public void A_project_that_waits_is_left_alone_and_says_what_it_waits_for()
    {
        using ProjectWorker worker = Worker(Store());

        Assert.Multiple(
            () => worker.Activity("check").ShouldBeNull(),
            () => worker.Enqueue("check", run: false).ShouldBeNull(),
            () => worker.Enqueue("run", run: true).ShouldBeNull(),
            () => worker.Activity("check").ShouldBe("waiting to be checked"),
            () => worker.Activity("run").ShouldBe("waiting to run"),
            () => worker.Enqueue("check", run: false).ShouldBe("waiting to be checked"),
            () => worker.Enqueue("check", run: true).ShouldBe("waiting to be checked"),
            () => worker.Remove(Source("run"), withReports: true).ShouldBe("waiting to run"));
    }

    [Fact]
    public void A_removed_project_can_be_added_again()
    {
        ProjectStore store = Store();
        store.Add(Source("app"));
        store.Add(Source("other"));
        using ProjectWorker worker = Worker(store);

        Should.NotThrow(() => worker.Remove(Source("app"), withReports: false)).ShouldBeNull();

        Assert.Multiple(
            () => store.Get("app").ShouldBeNull(),
            () => store.List().Select(p => p.Source.Project).ShouldBe(["other"]),
            () => worker.Activity("app").ShouldBeNull(),
            () => store.Add(Source("app")).ShouldBeTrue());
    }

    [Fact]
    public void A_project_that_cannot_be_removed_is_not_busy_for_good()
    {
        using ProjectWorker worker = Worker(new ProjectStore(Path.Combine(_folder, "none", "dashboard.db")));

        Assert.Multiple(
            () => Should.Throw<Microsoft.Data.Sqlite.SqliteException>(() => worker.Remove(Source("app"), withReports: false)),
            () => worker.Activity("app").ShouldBeNull());
    }

    [Fact]
    public async Task Without_an_interval_it_goes_on_until_it_is_stopped_and_then_ends_well()
    {
        using ProjectWorker worker = Worker(Store());

        await worker.StartAsync(Token);
        await Task.Delay(200, Token);
        worker.ExecuteTask!.IsCompleted.ShouldBeFalse();

        await Should.NotThrowAsync(() => worker.StopAsync(Token));
        worker.ExecuteTask.Status.ShouldBe(TaskStatus.RanToCompletion);
    }

    [Fact]
    public async Task It_can_be_stopped_while_it_waits_for_the_next_look()
    {
        using ProjectWorker worker = Worker(Store(), TimeSpan.FromHours(1));

        await worker.StartAsync(Token);
        await Should.NotThrowAsync(() => worker.StopAsync(Token));

        worker.ExecuteTask!.Status.ShouldBe(TaskStatus.RanToCompletion);
    }

    [Fact]
    public async Task It_says_what_goes_on_while_it_goes_on()
    {
        using var mutate = new FakeCommand(new FakeAnswer { DelayMilliseconds = 1500 });
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Runs:Command", mutate.FilePath), ("Dashboard:Runs:Enabled", "true"), ("Dashboard:Projects:Data", Path.Combine(_folder, "projects")));
        dashboard.App.Services.GetRequiredService<ProjectStore>().Add(Source("app", _folder));
        ProjectWorker worker = dashboard.App.Services.GetRequiredService<ProjectWorker>();

        worker.Enqueue("app", run: true).ShouldBeNull();
        for (int i = 0; i < 400 && mutate.Starts.Count == 0; i++)
        {
            await Task.Delay(25, Token);
        }

        string? activity = worker.Activity("app");
        AddedProject run = await dashboard.SettledAsync("app");

        Assert.Multiple(
            () => activity.ShouldBe("running mutation tests"),
            () => dashboard.Logged.ShouldContain("Information: Running the mutation tests of app local"),
            () => run.RunLog.ShouldBe(""),
            () => Path.GetFileName(Argument(mutate, "--output")).ShouldBe("output"),
            () => Path.GetDirectoryName(Path.GetDirectoryName(Argument(mutate, "--output"))).ShouldBe(Path.Combine(_folder, "projects")));
    }

    private static string Argument(FakeCommand program, string name)
    {
        string[] arguments = program.Calls.Single().Arguments;
        return arguments[Array.IndexOf(arguments, name) + 1];
    }

    [Fact]
    public async Task A_run_that_cannot_begin_has_no_output()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Runs:Command", "no-such-mutate"), ("Dashboard:Runs:Enabled", "true"));
        dashboard.App.Services.GetRequiredService<ProjectStore>().Add(Source("app", _folder));

        await dashboard.ActAsync(HttpMethod.Post, "/api/runs/app");

        (await dashboard.SettledAsync("app")).RunLog.ShouldBe("");
    }

    [Fact]
    public async Task The_report_of_a_run_that_could_not_upload_it_has_no_module()
    {
        using var mutate = new FakeCommand(new FakeAnswer
        {
            FolderArgument = "--output",
            FileName = ReportImporter.FileName,
            FileText = System.Text.Encoding.UTF8.GetString(ReportUploadDocument.ToUtf8Bytes(TestDashboard.Report(1, 1), null)),
        });
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Runs:Command", mutate.FilePath), ("Dashboard:Runs:Enabled", "true"));
        dashboard.App.Services.GetRequiredService<ProjectStore>().Add(Source("app", _folder));

        await dashboard.ActAsync(HttpMethod.Post, "/api/runs/app");
        await dashboard.SettledAsync("app");

        IReadOnlyList<VersionSummary> versions = (await dashboard.App.Services.GetRequiredService<IDashboardData>().ProjectAsync("app", null)).Versions;
        versions.Select(v => (v.Version, v.Module)).ShouldBe([("local", "")]);
    }

    [Fact]
    public async Task A_folder_may_be_in_any_of_the_allowed_ones_and_part_of_it_can_be_chosen()
    {
        string first = Directory.CreateDirectory(Path.Combine(_folder, "first")).FullName, second = Directory.CreateDirectory(Path.Combine(_folder, "second")).FullName;
        Directory.CreateDirectory(Path.Combine(second, "part"));
        await File.WriteAllBytesAsync(Path.Combine(second, ReportImporter.FileName), ReportUploadDocument.ToUtf8Bytes(TestDashboard.Report(1, 1), null), Token);
        await File.WriteAllTextAsync(Path.Combine(second, "file"), "", Token);
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Projects:Folders", $"{first},{second}"));
        ProjectStore store = dashboard.App.Services.GetRequiredService<ProjectStore>();
        store.Add(Source("all", second));
        store.Add(Source("part", second, "part"));
        store.Add(Source("file", second, "file"));
        foreach (string project in new[] { "all", "part", "file" })
        {
            await dashboard.ActAsync(HttpMethod.Post, "/api/checks/" + project);
        }

        await Assert.MultipleAsync(
            async () => Found(await dashboard.SettledAsync("all")).ShouldBe((1, null)),
            async () => Found(await dashboard.SettledAsync("part")).ShouldBe((0, null)),
            async () => Found(await dashboard.SettledAsync("file")).ShouldBe((0, "There is no folder file in it.")));

        static (int Reports, string? Error) Found(AddedProject project) => (project.Reports, project.Error);
    }

    [Fact]
    public void Files_that_may_only_be_read_are_deleted_too()
    {
        string deep = Directory.CreateDirectory(Path.Combine(_folder, "copy", ".git", "objects")).FullName;
        foreach (string file in new[] { Path.Combine(_folder, "copy", "top"), Path.Combine(deep, "pack") })
        {
            File.WriteAllText(file, "");
            File.SetAttributes(file, FileAttributes.ReadOnly);
        }

        Assert.Multiple(
            () => Should.NotThrow(() => ProjectWorker.DeleteFolder(Path.Combine(_folder, "copy"))),
            () => Directory.Exists(Path.Combine(_folder, "copy")).ShouldBeFalse());
    }
}

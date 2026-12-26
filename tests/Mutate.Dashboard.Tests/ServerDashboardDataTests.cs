using Microsoft.Extensions.DependencyInjection;
using MutateNet.Core;
using Shouldly;

namespace MutateNet.Dashboard.Tests;

/// <summary>What the pages get and ask for on the server.</summary>
public sealed class ServerDashboardDataTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 25, 0, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Directory.CreateTempSubdirectory("mutate-data-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static ServerDashboardData Data(TestDashboard dashboard) => dashboard.App.Services.GetRequiredService<ServerDashboardData>();

    [Fact]
    public async Task The_home_page_has_the_added_projects_and_a_project_its_own_runs()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        ProjectStore store = dashboard.App.Services.GetRequiredService<ProjectStore>();
        store.Add(new ProjectSource("b", ProjectKind.Repository, "https://host/b", "main", "", "", s_now));
        store.Add(new ProjectSource("a", ProjectKind.Folder, _folder, "", "", "", s_now));
        LiveRuns live = dashboard.App.Services.GetRequiredService<LiveRuns>();
        live.Start(new LiveRunStart("1", "a", "main", null, "1.0.0", s_now), "x");
        live.Start(new LiveRunStart("2", "b", "main", null, "1.0.0", s_now), "x");

        HomeData home = await Data(dashboard).HomeAsync();
        ProjectData project = await Data(dashboard).ProjectAsync("a", null);

        Assert.Multiple(
            () => home.Added.Select(p => (p.Project, p.Repository)).ShouldBe([("a", false), ("b", true)]),
            () => project.Live.ShouldHaveSingleItem().Run.Id.ShouldBe("1"),
            () => (project.Selected, project.History.Count).ShouldBe((null, 0)));
    }

    [Theory]
    [InlineData(null, 100.0)]
    [InlineData("", 100.0)]
    [InlineData("part", 100.0)]
    [InlineData("other", null)]
    public async Task No_module_is_all_of_them(string? module, double? score)
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync();
        await dashboard.UploadAsync("app/main?module=part", TestDashboard.Report(1, 0));

        (await Data(dashboard).ReportAsync("app", "main", module))?.Score.ShouldBe(score!.Value);
        ((await Data(dashboard).ReportAsync("app", "main", module)) is null).ShouldBe(score is null);
    }

    [Fact]
    public async Task What_was_asked_for_is_answered_and_logged()
    {
        await using TestDashboard dashboard = await TestDashboard.StartAsync(true, ("Dashboard:Projects:Folders", _folder));
        ServerDashboardData data = Data(dashboard);
        var project = new NewProject("app", _folder, null, null, null, null);

        ActionResult added = await data.AddAsync(TestDashboard.GlobalKey, project);
        ActionResult again = await data.AddAsync(TestDashboard.GlobalKey, project);
        ActionResult wrong = await data.AddAsync("wrong", project);
        ActionResult elsewhere = await data.AddAsync(TestDashboard.GlobalKey, project with { Folder = "/elsewhere" });
        await dashboard.SettledAsync("app");
        ActionResult unknown = await data.ActAsync(TestDashboard.GlobalKey, "none", ProjectAction.Check);
        ActionResult removed = await data.ActAsync(TestDashboard.GlobalKey, "app", ProjectAction.Remove);

        Assert.Multiple(
            () => added.ShouldBe(new ActionResult(201, "app", null)),
            () => again.ShouldBe(new ActionResult(409, null, "There is a project app already. Give this one another name, or remove that one first.")),
            () => wrong.ShouldBe(new ActionResult(401, null, "That key is missing or not one that may add or change projects.")),
            () => elsewhere.Status.ShouldBe(400),
            () => elsewhere.Error.ShouldNotBeNullOrEmpty(),
            () => unknown.ShouldBe(new ActionResult(404, null, "No project none was added to this dashboard.")),
            () => removed.ShouldBe(new ActionResult(200, "app", null)),
            () => dashboard.Logged.ShouldContain($"Information: Added app from {_folder}"),
            () => dashboard.Logged.ShouldContain("Information: Remove asked for app"));
    }
}

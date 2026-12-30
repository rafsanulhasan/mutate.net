using MutateNet.Core;

namespace MutateNet.Dashboard.Tests;

public sealed class ReportQueriesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset s_start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // The reports of a version: its latest upload of every module, as the store gives them.
    private sealed class Store(params StoredReport[] reports) : IReportStore
    {
        public Task<StoredReport?> GetLatestAsync(string project, string version, string module, CancellationToken cancellationToken) =>
            Task.FromResult(reports.SingleOrDefault(r => r.Module == module));

        public Task<IReadOnlyList<StoredReport>> GetLatestPerModuleAsync(string project, string version, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StoredReport>>(reports);

        public Task InitializeAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<long> SaveAsync(ReportUpload upload, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ScorePoint>> GetHistoryAsync(string project, string version, string? module, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ProjectSummary>> ListProjectsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<VersionSummary>> ListVersionsAsync(string project, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    // Ends in a line break, which the document it is read into would not keep.
    private static StoredReport Stored(long id, string module, int killed, int survived)
    {
        string path = $"/src/{module}.csproj";
        MutationReport made = TestDashboard.Report(killed, survived, path);
        var report = new MutationReport
        {
            ToolVersion = $"1.0.{id}",
            StartedAt = s_start.AddHours(id),
            EndedAt = s_start.AddHours(id + 1),
            Phases = [new ReportPhase(module, id)],
            Projects = [.. made.Projects.Select(p => p with { Coverage = new ReportCoverage { Lines = new CoverageFigure(killed, killed + survived) } })],
            Score = made.Score,
        };
        var sources = new Dictionary<string, IReadOnlyDictionary<string, string>> { [path] = new Dictionary<string, string> { ["Calc.cs"] = $"// {module}" } };
        string json = System.Text.Encoding.UTF8.GetString(ReportUploadDocument.ToUtf8Bytes(report, sources)) + "\n";
        return new StoredReport(id, "p", "main", module, s_start.AddDays(id), report.Score, report.ToolVersion, json);
    }

    [Fact]
    public async Task The_report_without_a_module_stands_for_the_version_and_names_the_modules()
    {
        StoredReport whole = Stored(1, "", 3, 1), core = Stored(2, "core", 1, 0);
        var queries = new ReportQueries(new Store(whole, core));

        LatestReport latest = (await queries.LatestAsync("p", "main", null, Token))!;

        Assert.Equal((whole.Json, whole.Score, whole.UploadedAt, "1.0.1"), (latest.Json, latest.Score, latest.UploadedAt, latest.ToolVersion));
        Assert.Equal(["", "core"], latest.Modules);
        Assert.Equal(whole.Score, await queries.ScoreAsync("p", "main", null, Token));
    }

    [Fact]
    public async Task A_module_has_its_own_report_or_none()
    {
        StoredReport core = Stored(1, "core", 3, 1), web = Stored(2, "web", 0, 1);
        var queries = new ReportQueries(new Store(core, web));

        LatestReport latest = (await queries.LatestAsync("p", "main", "web", Token))!;

        Assert.Equal((web.Json, web.Score), (latest.Json, latest.Score));
        Assert.Equal(["core", "web"], latest.Modules);
        Assert.Equal(web.Score, await queries.ScoreAsync("p", "main", "web", Token));
        Assert.Null(await queries.LatestAsync("p", "main", "other", Token));
        Assert.Null(await queries.ScoreAsync("p", "main", "other", Token));
    }

    [Fact]
    public async Task The_only_module_stands_for_the_version_as_it_was_sent()
    {
        StoredReport core = Stored(1, "core", 3, 1);
        var queries = new ReportQueries(new Store(core));

        LatestReport latest = (await queries.LatestAsync("p", "main", null, Token))!;

        Assert.Equal((core.Json, core.Score, core.UploadedAt, "1.0.1"), (latest.Json, latest.Score, latest.UploadedAt, latest.ToolVersion));
        Assert.Equal(["core"], latest.Modules);
    }

    [Fact]
    public async Task Several_modules_are_merged_into_one_report_as_new_as_the_newest()
    {
        var queries = new ReportQueries(new Store(Stored(5, "core", 3, 1), Stored(2, "web", 0, 4)));

        LatestReport latest = (await queries.LatestAsync("p", "main", null, Token))!;

        Assert.Equal((s_start.AddDays(5), "1.0.5"), (latest.UploadedAt, latest.ToolVersion));
        Assert.Equal(["core", "web"], latest.Modules);
        Assert.Equal((3, 5), (latest.Score.Killed, latest.Score.Survived));
        Assert.Equal(latest.Score, await queries.ScoreAsync("p", "main", null, Token));
        (MutationReport report, Dictionary<string, Dictionary<string, string>> sources) = ReportUploadDocument.Read(System.Text.Encoding.UTF8.GetBytes(latest.Json));
        Assert.Equal(("1.0.5", s_start.AddHours(2), s_start.AddHours(6)), (report.ToolVersion, report.StartedAt, report.EndedAt));
        Assert.Equal([new ReportPhase("core", 5), new ReportPhase("web", 2)], report.Phases);
        Assert.Equal(["/src/core.csproj", "/src/web.csproj"], report.Projects.Select(p => p.Path));
        Assert.Equal(latest.Score, report.Score);
        Assert.Equal(new CoverageFigure(3, 8), report.Coverage!.Lines);
        Assert.Equal(["// core", "// web"], new[] { "core", "web" }.Select(m => sources[$"/src/{m}.csproj"]["Calc.cs"]));
    }

    [Fact]
    public async Task Without_reports_there_is_no_score()
    {
        var queries = new ReportQueries(new Store());

        Assert.Null(await queries.LatestAsync("p", "main", null, Token));
        Assert.Null(await queries.ScoreAsync("p", "main", null, Token));
    }

    [Fact]
    public void A_sum_adds_up_every_count() =>
        Assert.Equal(new MutationScore(11, 22, 33, 44, 55, 66, 77, 88, 99, 110, MutationScore.StopsCount),
            MutationScore.Sum([new(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, MutationScore.StopsCount), new(10, 20, 30, 40, 50, 60, 70, 80, 90, 100, MutationScore.StopsCount)]));
}

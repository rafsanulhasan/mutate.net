using Microsoft.Data.Sqlite;
using MutateNet.Core;
using Xunit;

namespace MutateNet.Dashboard.Tests;

/// <summary>What the report database keeps, and how it opens one written by an earlier version.</summary>
public sealed class ReportStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"mutate-store-{Guid.NewGuid():N}.db");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (string file in new[] { _path, _path + "-wal", _path + "-shm" })
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task Every_count_is_kept_with_the_rule_for_the_score()
    {
        var store = new SqliteReportStore(_path);
        await store.InitializeAsync(Token);
        var score = new MutationScore(Killed: 6, Survived: 1, Timeout: 2, HitLimit: 3, NoCoverage: 1, CompileError: 4, RuntimeError: 0, Ignored: 5, Pending: 0, Unconfirmed: 7, ScoringRule: MutationScore.StopsCount);
        await store.SaveAsync(new ReportUpload("p", "main", "", DateTimeOffset.UnixEpoch, score, "1.0.0", "{}"), Token);

        ScorePoint point = Assert.Single(await store.GetHistoryAsync("p", "main", null, 10, Token));

        Assert.Equal((13, 6, 1, 1), (point.Total, point.Killed, point.Survived, point.NoCoverage));
        Assert.Equal((2, 3, 4, 7, MutationScore.StopsCount), (point.Timeout, point.HitLimit, point.CompileError, point.Unconfirmed, point.ScoringRule));
        Assert.Equal(100.0 * 11 / 13, point.Score);
        Assert.Equal(score, (await store.GetLatestAsync("p", "main", "", Token))!.Score);
    }

    [Fact]
    public async Task The_history_is_of_one_module_or_of_all_and_has_the_latest_uploads_oldest_first()
    {
        var store = new SqliteReportStore(_path);
        await store.InitializeAsync(Token);
        foreach ((string module, int killed) in new[] { ("", 1), ("core", 2), ("", 3), ("core", 4), ("web", 5) })
        {
            await store.SaveAsync(new ReportUpload("p", "main", module, DateTimeOffset.UnixEpoch.AddDays(killed), new MutationScore(killed, 0, 0, 0, 0, 0, 0, 0, 0, 0, MutationScore.StopsCount), $"1.0.{killed}", "{}"), Token);
        }

        async Task<(string, int, DateTimeOffset, string)[]> History(string? module, int limit) =>
            [.. (await store.GetHistoryAsync("p", "main", module, limit, Token)).Select(p => (p.Module, p.Killed, p.UploadedAt, p.ToolVersion))];

        (string, int, DateTimeOffset, string) Row(string module, int killed) => (module, killed, DateTimeOffset.UnixEpoch.AddDays(killed), $"1.0.{killed}");
        Assert.Equal([Row("", 1), Row("core", 2), Row("", 3), Row("core", 4), Row("web", 5)], await History(null, 10));
        Assert.Equal([Row("core", 4), Row("web", 5)], await History(null, 2));
        Assert.Equal([Row("core", 2), Row("core", 4)], await History("core", 10));
        Assert.Equal([Row("", 1), Row("", 3)], await History("", 10));
        Assert.Equal([Row("core", 4)], await History("core", 1));
    }

    [Fact]
    public async Task The_folder_of_the_database_is_created()
    {
        string folder = Path.ChangeExtension(_path, null);
        var store = new SqliteReportStore(Path.Combine(folder, "data", "dashboard.db"));

        await store.InitializeAsync(Token);

        Assert.Empty(await store.ListProjectsAsync(Token));
        SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task An_upload_is_needed() =>
        Assert.Equal("upload", (await Assert.ThrowsAsync<ArgumentNullException>(() => new SqliteReportStore(_path).SaveAsync(null!, Token))).ParamName);

    [Fact]
    public async Task A_database_from_an_older_version_opens_and_its_reports_keep_their_rule()
    {
        await using (var connection = new SqliteConnection($"Data Source={_path}"))
        {
            await connection.OpenAsync(Token);
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE reports (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, project TEXT NOT NULL, version TEXT NOT NULL, module TEXT NOT NULL,
                    uploaded_at INTEGER NOT NULL, total INTEGER NOT NULL, killed INTEGER NOT NULL, survived INTEGER NOT NULL,
                    timeout INTEGER NOT NULL, no_coverage INTEGER NOT NULL, compile_error INTEGER NOT NULL, runtime_error INTEGER NOT NULL,
                    ignored INTEGER NOT NULL, pending INTEGER NOT NULL, tool_version TEXT NOT NULL, report TEXT NOT NULL);
                INSERT INTO reports (project, version, module, uploaded_at, total, killed, survived, timeout, no_coverage, compile_error, runtime_error, ignored, pending, tool_version, report)
                VALUES ('p', 'main', '', 0, 12, 3, 1, 2, 0, 6, 0, 0, 0, '0.9.0', '{"old":true}');
                """;
            await command.ExecuteNonQueryAsync(Token);
        }

        var store = new SqliteReportStore(_path);
        await store.InitializeAsync(Token);
        await store.InitializeAsync(Token);

        StoredReport? report = await store.GetLatestAsync("p", "main", "", Token);
        Assert.NotNull(report);
        Assert.Equal("{\"old\":true}", report.Json);
        Assert.Equal("0.9.0", report.ToolVersion);
        Assert.Equal((4, 2, 0, 6), (report.Score.Total, report.Score.Timeout, report.Score.HitLimit, report.Score.CompileError));
        Assert.Equal(75, report.Score.Score);

        // The same counts, uploaded now, score by the rule of now.
        MutationScore now = report.Score with { ScoringRule = MutationScore.StopsCount };
        await store.SaveAsync(new ReportUpload("p", "main", "", DateTimeOffset.UnixEpoch.AddDays(1), now, "1.0.0", "{}"), Token);
        IReadOnlyList<ScorePoint> history = await store.GetHistoryAsync("p", "main", null, 10, Token);
        Assert.Equal([(MutationScore.StopsLeftOut, 75.0), (MutationScore.StopsCount, 500.0 / 6)], history.Select(h => (h.ScoringRule, h.Score!.Value)));
    }
}

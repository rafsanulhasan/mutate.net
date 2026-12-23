using System.Globalization;
using Microsoft.Data.Sqlite;
using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>Keeps reports in one SQLite file: simple to back up, nothing else to run.</summary>
internal sealed class SqliteReportStore : IReportStore
{
    private const string Columns = "id, project, version, module, uploaded_at, total, killed, survived, timeout, no_coverage, compile_error, runtime_error, ignored, pending, tool_version, hit_limit";
    private readonly string _connectionString;
    private readonly string _path;

    public SqliteReportStore(string path)
    {
        _path = Path.GetFullPath(path);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = _path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = true }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        if (Path.GetDirectoryName(_path) is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
        }

        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS reports (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                project TEXT NOT NULL,
                version TEXT NOT NULL,
                module TEXT NOT NULL,
                uploaded_at INTEGER NOT NULL,
                total INTEGER NOT NULL,
                killed INTEGER NOT NULL,
                survived INTEGER NOT NULL,
                timeout INTEGER NOT NULL,
                no_coverage INTEGER NOT NULL,
                compile_error INTEGER NOT NULL,
                runtime_error INTEGER NOT NULL,
                ignored INTEGER NOT NULL,
                pending INTEGER NOT NULL,
                tool_version TEXT NOT NULL,
                hit_limit INTEGER NOT NULL DEFAULT 0,
                report TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS reports_key ON reports (project, version, module, id);
            """, cancellationToken).ConfigureAwait(false);
        await using SqliteCommand columns = connection.CreateCommand();
        columns.CommandText = "SELECT COUNT(*) FROM pragma_table_info('reports') WHERE name = 'hit_limit'";
        if (Convert.ToInt64(await columns.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture) == 0)
        {
            // A database from before hit limits were counted on their own: its timeouts include them.
            await ExecuteAsync(connection, "ALTER TABLE reports ADD COLUMN hit_limit INTEGER NOT NULL DEFAULT 0", cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<long> SaveAsync(ReportUpload upload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO reports (project, version, module, uploaded_at, total, killed, survived, timeout, no_coverage, compile_error, runtime_error, ignored, pending, tool_version, hit_limit, report)
            VALUES ($project, $version, $module, $uploadedAt, $total, $killed, $survived, $timeout, $noCoverage, $compileError, $runtimeError, $ignored, $pending, $toolVersion, $hitLimit, $report);
            SELECT last_insert_rowid();
            """;
        MutationScore s = upload.Score;
        command.Parameters.AddWithValue("$project", upload.Project);
        command.Parameters.AddWithValue("$version", upload.Version);
        command.Parameters.AddWithValue("$module", upload.Module);
        command.Parameters.AddWithValue("$uploadedAt", upload.UploadedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$total", s.Total);
        command.Parameters.AddWithValue("$killed", s.Killed);
        command.Parameters.AddWithValue("$survived", s.Survived);
        command.Parameters.AddWithValue("$timeout", s.Timeout);
        command.Parameters.AddWithValue("$hitLimit", s.HitLimit);
        command.Parameters.AddWithValue("$noCoverage", s.NoCoverage);
        command.Parameters.AddWithValue("$compileError", s.CompileError);
        command.Parameters.AddWithValue("$runtimeError", s.RuntimeError);
        command.Parameters.AddWithValue("$ignored", s.Ignored);
        command.Parameters.AddWithValue("$pending", s.Pending);
        command.Parameters.AddWithValue("$toolVersion", upload.ToolVersion);
        command.Parameters.AddWithValue("$report", upload.Json);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

    public async Task<StoredReport?> GetLatestAsync(string project, string version, string module, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns}, report FROM reports WHERE project = $project AND version = $version AND module = $module ORDER BY id DESC LIMIT 1";
        command.Parameters.AddWithValue("$project", project);
        command.Parameters.AddWithValue("$version", version);
        command.Parameters.AddWithValue("$module", module);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadReport(reader) : null;
    }

    public async Task<IReadOnlyList<StoredReport>> GetLatestPerModuleAsync(string project, string version, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {Columns}, report FROM reports WHERE id IN (
                SELECT MAX(id) FROM reports WHERE project = $project AND version = $version GROUP BY module)
            ORDER BY module
            """;
        command.Parameters.AddWithValue("$project", project);
        command.Parameters.AddWithValue("$version", version);
        var reports = new List<StoredReport>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            reports.Add(ReadReport(reader));
        }

        return reports;
    }

    public async Task<IReadOnlyList<ScorePoint>> GetHistoryAsync(string project, string version, string? module, int limit, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT * FROM (
                SELECT {Columns} FROM reports WHERE project = $project AND version = $version {(module is null ? "" : "AND module = $module")}
                ORDER BY id DESC LIMIT $limit)
            ORDER BY id
            """;
        command.Parameters.AddWithValue("$project", project);
        command.Parameters.AddWithValue("$version", version);
        command.Parameters.AddWithValue("$limit", limit);
        if (module is not null)
        {
            command.Parameters.AddWithValue("$module", module);
        }

        var points = new List<ScorePoint>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            MutationScore score = ReadScore(reader);
            points.Add(new ScorePoint(ReadTime(reader), reader.GetString(3), score.Score, score.CoveredScore, score.Killed, score.Survived, score.Timeout, score.HitLimit, score.CompileError, score.NoCoverage, score.Total, reader.GetString(14)));
        }

        return points;
    }

    public async Task<IReadOnlyList<ProjectSummary>> ListProjectsAsync(CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {Columns},
                (SELECT COUNT(DISTINCT version) FROM reports c WHERE c.project = r.project),
                (SELECT COUNT(*) FROM reports c WHERE c.project = r.project)
            FROM reports r WHERE id IN (SELECT MAX(id) FROM reports GROUP BY project)
            ORDER BY id DESC
            """;
        var projects = new List<ProjectSummary>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            projects.Add(new ProjectSummary(reader.GetString(1), reader.GetInt32(16), reader.GetInt32(17), ReadTime(reader), reader.GetString(2), reader.GetString(3), ReadScore(reader).Score));
        }

        return projects;
    }

    public async Task<IReadOnlyList<VersionSummary>> ListVersionsAsync(string project, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {Columns}, (SELECT COUNT(*) FROM reports c WHERE c.project = r.project AND c.version = r.version AND c.module = r.module)
            FROM reports r WHERE id IN (SELECT MAX(id) FROM reports WHERE project = $project GROUP BY version, module)
            ORDER BY id DESC
            """;
        command.Parameters.AddWithValue("$project", project);
        var versions = new List<VersionSummary>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            MutationScore score = ReadScore(reader);
            versions.Add(new VersionSummary(reader.GetString(2), reader.GetString(3), score.Score, score.Total, reader.GetInt32(16), ReadTime(reader)));
        }

        return versions;
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static StoredReport ReadReport(SqliteDataReader reader) =>
        new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), ReadTime(reader), ReadScore(reader), reader.GetString(14), reader.GetString(16));

    private static DateTimeOffset ReadTime(SqliteDataReader reader) => DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4));

    // Columns 6..13: killed, survived, timeout, no_coverage, compile_error, runtime_error, ignored, pending; 15: hit_limit.
    // The total (5) is not read: it follows from the counts, and older rows counted every mutant in it.
    private static MutationScore ReadScore(SqliteDataReader reader) =>
        new(reader.GetInt32(6), reader.GetInt32(7), reader.GetInt32(8), reader.GetInt32(15), reader.GetInt32(9), reader.GetInt32(10), reader.GetInt32(11), reader.GetInt32(12), reader.GetInt32(13));
}

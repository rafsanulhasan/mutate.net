using Microsoft.Data.Sqlite;

namespace MutateNet.Dashboard;

/// <summary>Keeps the added projects, in the same SQLite file as the reports.</summary>
internal sealed class ProjectStore
{
    private const string Columns = "project, kind, location, branch, directory, arguments, added_at, checked_at, commit_id, reports, error, run_at, run_error, run_log";
    private readonly string _connectionString;

    public ProjectStore(string path) =>
        _connectionString = new SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(path), Mode = SqliteOpenMode.ReadWriteCreate }.ToString();

    /// <summary>Creates the table if it does not exist yet. The reports' store has created the folder.</summary>
    public Task InitializeAsync(CancellationToken cancellationToken) => ExecuteAsync("""
        CREATE TABLE IF NOT EXISTS projects (
            project TEXT PRIMARY KEY,
            kind TEXT NOT NULL,
            location TEXT NOT NULL,
            branch TEXT NOT NULL,
            directory TEXT NOT NULL,
            arguments TEXT NOT NULL,
            added_at INTEGER NOT NULL,
            checked_at INTEGER,
            commit_id TEXT,
            reports INTEGER NOT NULL DEFAULT 0,
            error TEXT,
            run_at INTEGER,
            run_error TEXT,
            run_log TEXT
        );
        """, [], cancellationToken);

    /// <summary>Adds a project; false when one of that name was added before.</summary>
    public async Task<bool> AddAsync(ProjectSource source, CancellationToken cancellationToken) =>
        await ExecuteAsync("""
            INSERT INTO projects (project, kind, location, branch, directory, arguments, added_at)
            VALUES ($project, $kind, $location, $branch, $directory, $arguments, $addedAt) ON CONFLICT (project) DO NOTHING
            """,
            [
                ("$project", source.Project), ("$kind", source.Kind.ToString()), ("$location", source.Location), ("$branch", source.Branch),
                ("$directory", source.Directory), ("$arguments", source.Arguments), ("$addedAt", source.AddedAt.ToUnixTimeMilliseconds()),
            ], cancellationToken).ConfigureAwait(false) > 0;

    /// <summary>Forgets a project; its reports stay unless <paramref name="withReports"/>.</summary>
    public async Task RemoveAsync(string project, bool withReports, CancellationToken cancellationToken)
    {
        await ExecuteAsync("DELETE FROM projects WHERE project = $project", [("$project", project)], cancellationToken).ConfigureAwait(false);
        if (withReports)
        {
            await ExecuteAsync("DELETE FROM reports WHERE project = $project", [("$project", project)], cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Records what came of looking for reports.</summary>
    public Task SetCheckedAsync(string project, DateTimeOffset at, string? commit, int reports, string? error, CancellationToken cancellationToken) =>
        ExecuteAsync("UPDATE projects SET checked_at = $at, commit_id = COALESCE($commit, commit_id), reports = $reports, error = $error WHERE project = $project",
            [("$project", project), ("$at", at.ToUnixTimeMilliseconds()), ("$commit", commit), ("$reports", reports), ("$error", error)], cancellationToken);

    /// <summary>Records what came of a run.</summary>
    public Task SetRunAsync(string project, DateTimeOffset at, string? error, string log, CancellationToken cancellationToken) =>
        ExecuteAsync("UPDATE projects SET run_at = $at, run_error = $error, run_log = $log WHERE project = $project",
            [("$project", project), ("$at", at.ToUnixTimeMilliseconds()), ("$error", error), ("$log", log)], cancellationToken);

    /// <summary>One added project, or null.</summary>
    public async Task<TrackedProject?> GetAsync(string project, CancellationToken cancellationToken) =>
        (await QueryAsync("WHERE project = $project", project, cancellationToken).ConfigureAwait(false)).SingleOrDefault();

    /// <summary>Every added project, by name.</summary>
    public Task<IReadOnlyList<TrackedProject>> ListAsync(CancellationToken cancellationToken) => QueryAsync("ORDER BY project", null, cancellationToken);

    private async Task<IReadOnlyList<TrackedProject>> QueryAsync(string rest, string? project, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM projects {rest}";
        if (project is not null)
        {
            command.Parameters.AddWithValue("$project", project);
        }

        var projects = new List<TrackedProject>();
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            projects.Add(new TrackedProject(
                new ProjectSource(reader.GetString(0), Enum.Parse<ProjectKind>(reader.GetString(1)), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5), Time(reader, 6)!.Value),
                new ProjectState(Time(reader, 7), Text(reader, 8), reader.GetInt32(9), Text(reader, 10), Time(reader, 11), Text(reader, 12), Text(reader, 13))));
        }

        return projects;
    }

    private async Task<int> ExecuteAsync(string sql, (string Name, object? Value)[] parameters, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object? value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string? Text(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

    private static DateTimeOffset? Time(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(column));
}

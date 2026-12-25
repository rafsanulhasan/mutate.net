using Microsoft.Data.Sqlite;

namespace MutateNet.Dashboard;

/// <summary>Keeps the added projects, in the same SQLite file as the reports. SQLite has no asynchronous calls, and so neither has this.</summary>
internal sealed class ProjectStore
{
    private const string Columns = "project, kind, location, branch, directory, arguments, added_at, checked_at, commit_id, reports, error, run_at, run_error, run_log";
    private readonly string _connectionString;

    public ProjectStore(string path) =>
        _connectionString = new SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(path), Mode = SqliteOpenMode.ReadWriteCreate }.ToString();

    /// <summary>Creates the table if it does not exist yet. The reports' store has created the folder.</summary>
    public void Initialize() => Execute("""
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
        """, []);

    /// <summary>Adds a project; false when one of that name was added before.</summary>
    public bool Add(ProjectSource source) =>
        Execute("""
            INSERT INTO projects (project, kind, location, branch, directory, arguments, added_at)
            VALUES ($project, $kind, $location, $branch, $directory, $arguments, $addedAt) ON CONFLICT (project) DO NOTHING
            """,
            [
                ("$project", source.Project), ("$kind", source.Kind.ToString()), ("$location", source.Location), ("$branch", source.Branch),
                ("$directory", source.Directory), ("$arguments", source.Arguments), ("$addedAt", source.AddedAt.ToUnixTimeMilliseconds()),
            ]) > 0;

    /// <summary>Forgets a project; its reports stay unless <paramref name="withReports"/>.</summary>
    public void Remove(string project, bool withReports)
    {
        Execute("DELETE FROM projects WHERE project = $project", [("$project", project)]);
        if (withReports)
        {
            Execute("DELETE FROM reports WHERE project = $project", [("$project", project)]);
        }
    }

    /// <summary>Records what came of looking for reports.</summary>
    public void SetChecked(string project, DateTimeOffset at, string? commit, int reports, string? error) =>
        Execute("UPDATE projects SET checked_at = $at, commit_id = COALESCE($commit, commit_id), reports = $reports, error = $error WHERE project = $project",
            [("$project", project), ("$at", at.ToUnixTimeMilliseconds()), ("$commit", commit), ("$reports", reports), ("$error", error)]);

    /// <summary>Records what came of a run.</summary>
    public void SetRun(string project, DateTimeOffset at, string? error, string log) =>
        Execute("UPDATE projects SET run_at = $at, run_error = $error, run_log = $log WHERE project = $project",
            [("$project", project), ("$at", at.ToUnixTimeMilliseconds()), ("$error", error), ("$log", log)]);

    /// <summary>One added project, or null.</summary>
    public TrackedProject? Get(string project) =>
        Query(project).SingleOrDefault();

    /// <summary>Every added project, by name.</summary>
    public IReadOnlyList<TrackedProject> List() => Query(null);

    // One project, or all of them by name.
    private List<TrackedProject> Query(string? project)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM projects WHERE $project IS NULL OR project = $project ORDER BY project";
        command.Parameters.AddWithValue("$project", (object?)project ?? DBNull.Value);

        var projects = new List<TrackedProject>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            projects.Add(new TrackedProject(
                new ProjectSource(reader.GetString(0), Enum.Parse<ProjectKind>(reader.GetString(1)), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5), Time(reader, 6)!.Value),
                new ProjectState(Time(reader, 7), Text(reader, 8), reader.GetInt32(9), Text(reader, 10), Time(reader, 11), Text(reader, 12), Text(reader, 13))));
        }

        return projects;
    }

    private int Execute(string sql, (string Name, object? Value)[] parameters)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object? value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command.ExecuteNonQuery();
    }

    private static string? Text(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

    private static DateTimeOffset? Time(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(column));
}

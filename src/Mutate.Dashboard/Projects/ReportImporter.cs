using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>Finds the reports in a project's folder and stores those the dashboard does not have yet.</summary>
internal sealed class ReportImporter(IReportStore store, DashboardOptions options, TimeProvider time)
{
    /// <summary>The report that <c>mutate run</c> writes.</summary>
    public const string FileName = "mutate-report.json";

    private const string OutputFolder = ".mutate";
    private const int MaxDepth = 8;
    private const int MaxReports = 100;
    private static readonly HashSet<string> s_skipped = new([".git", "node_modules", "bin", "obj", ".venv", "venv", "__pycache__", "target"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Stores every new report below <paramref name="directory"/>, itself <paramref name="root"/> or below it. The one of
    /// the folder itself has no module; one of a folder further down has that folder as its module.
    /// </summary>
    /// <returns>How many reports there are, and what is wrong with those that could not be read.</returns>
    public async Task<(int Found, string? Problem)> ImportAllAsync(string project, string version, string root, string directory, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        int found = 0;
        foreach (string file in Find(directory).Take(MaxReports))
        {
            string folder = Path.GetDirectoryName(file)!;
            if (Path.GetFileName(folder) == OutputFolder)
            {
                folder = Path.GetDirectoryName(folder)!;
            }

            string module = Path.GetRelativePath(directory, folder).Replace('\\', '/');
            try
            {
                await ImportAsync(project, version, module == "." ? "" : module, root, file, cancellationToken).ConfigureAwait(false);
                found++;
            }
            catch (ProjectException ex)
            {
                problems.Add($"{Path.GetRelativePath(root, file).Replace('\\', '/')}: {ex.Message}");
            }
        }

        return (found, problems.Count == 0 ? null : string.Join("\n", problems));
    }

    /// <summary>Stores a report unless the dashboard has it, or a newer one, already.</summary>
    /// <returns>True when it was stored.</returns>
    public async Task<bool> ImportAsync(string project, string version, string module, string root, string file, CancellationToken cancellationToken)
    {
        MutationReport report;
        try
        {
            if (new FileInfo(file).Length > options.MaxReportBytes)
            {
                throw new ProjectException($"it is larger than {options.MaxReportBytes} bytes.");
            }

            report = ReportUploadDocument.Read(await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false)).Report;
        }
        catch (JsonException ex)
        {
            throw new ProjectException("it is not a mutate.net report: " + ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ProjectException("it cannot be read: " + ex.Message);
        }

        // The newest report wins, and the time it ended tells which that is, so a time to come would win for good.
        if (report.EndedAt > time.GetUtcNow().AddDays(1))
        {
            throw new ProjectException($"it ended at {report.EndedAt:u}, which is still to come.");
        }

        IReadOnlyList<ScorePoint> latest = await store.GetHistoryAsync(project, version, module, 1, cancellationToken).ConfigureAwait(false);
        if (latest.Count > 0 && latest[0].UploadedAt.ToUnixTimeMilliseconds() >= report.EndedAt.ToUnixTimeMilliseconds())
        {
            return false;
        }

        string json = System.Text.Encoding.UTF8.GetString(ReportUploadDocument.ToUtf8Bytes(report, Sources(report, root)));
        await store.SaveAsync(new ReportUpload(project, version, module, report.EndedAt, report.Score, report.ToolVersion, json), cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static IEnumerable<string> Find(string directory)
    {
        var folders = new Queue<(string Path, int Depth)>([(directory, 0)]);
        while (folders.TryDequeue(out (string Path, int Depth) at))
        {
            FileSystemInfo[] entries;
            try
            {
                entries = new DirectoryInfo(at.Path).GetFileSystemInfos();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (FileSystemInfo entry in entries.OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                if (entry is FileInfo && entry.Name == FileName && entry.LinkTarget is null)
                {
                    yield return entry.FullName;
                }
                // Not into .mutate's own folders: they hold copies of the project.
                else if (entry is DirectoryInfo && at.Depth < MaxDepth && !s_skipped.Contains(entry.Name) && Path.GetFileName(at.Path) != OutputFolder && entry.LinkTarget is null)
                {
                    folders.Enqueue((entry.FullName, at.Depth + 1));
                }
            }
        }
    }

    // The text of the mutated files, as the reporter sends it with an upload, as far as the size limit allows.
    private Dictionary<string, IReadOnlyDictionary<string, string>> Sources(MutationReport report, string root)
    {
        var sources = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        long left = options.MaxReportBytes;
        foreach (ReportProject project in report.Projects)
        {
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            sources[project.Path] = files;
            if (ProjectFolder(root, project.Path) is not { } folder)
            {
                continue;
            }

            foreach (ReportFile file in project.Files)
            {
                if (SafePath.Find(root, Path.Combine(folder, file.Path.Replace('\\', '/'))) is not { } path || !File.Exists(path) || new FileInfo(path).Length > left)
                {
                    continue;
                }

                try
                {
                    files[file.Path] = File.ReadAllText(path);
                    left -= files[file.Path].Length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Shown without its source.
                }
            }
        }

        return sources;
    }

    /// <summary>
    /// The folder of a report's project. A report has the full path from the machine that made it, which may be another one:
    /// /home/ci/work/src/App/App.csproj is then the longest end of it that exists here, such as src/App/App.csproj.
    /// </summary>
    internal static string? ProjectFolder(string root, string projectPath)
    {
        string? found = SafePath.Find(root, projectPath);
        string[] parts = projectPath.Split('/', '\\');
        for (int skip = 1; found is null && skip < parts.Length; skip++)
        {
            found = parts[skip].Length == 0 ? null : SafePath.Find(root, string.Join('/', parts[skip..]));
        }

        return found is null || Directory.Exists(found) ? found : Path.GetDirectoryName(found);
    }
}

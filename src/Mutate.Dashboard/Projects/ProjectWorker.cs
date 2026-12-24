using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;

namespace MutateNet.Dashboard;

/// <summary>
/// Looks for reports in the added projects, when asked and every few minutes, and runs their mutation tests when asked.
/// One project is looked at at a time, and one runs at a time, but a long run does not keep the others from being looked at.
/// </summary>
internal sealed partial class ProjectWorker(ProjectStore projects, GitClient git, ReportImporter importer, MutationRunner runner, DashboardOptions options, TimeProvider time, ILogger<ProjectWorker> logger) : BackgroundService
{
    private readonly Channel<string> _checks = Channel.CreateUnbounded<string>();
    private readonly Channel<string> _runs = Channel.CreateUnbounded<string>();
    private readonly ConcurrentDictionary<string, string> _activity = new(StringComparer.Ordinal);

    private const string WaitingToCheck = "waiting to be checked", Checking = "checking", WaitingToRun = "waiting to run", Running = "running mutation tests", Removing = "being removed";

    /// <summary>What happens to a project at this moment, or null.</summary>
    public string? Activity(string project) => _activity.GetValueOrDefault(project);

    /// <summary>Asks for a look or a run; false when something is already going on.</summary>
    public bool Enqueue(string project, bool run) =>
        _activity.TryAdd(project, run ? WaitingToRun : WaitingToCheck) && (run ? _runs : _checks).Writer.TryWrite(project);

    /// <summary>Forgets a project and deletes what the dashboard made for it; false when something is going on with it.</summary>
    public async Task<bool> RemoveAsync(ProjectSource source, bool withReports, CancellationToken cancellationToken)
    {
        if (!_activity.TryAdd(source.Project, Removing))
        {
            return false;
        }

        try
        {
            await projects.RemoveAsync(source.Project, withReports, cancellationToken).ConfigureAwait(false);
            DeleteFolder(DataFolder(source));
            return true;
        }
        finally
        {
            _activity.TryRemove(source.Project, out _);
        }
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        WorkAsync(_checks.Reader, Checking, CheckAsync, stoppingToken),
        WorkAsync(_runs.Reader, Running, RunAsync, stoppingToken),
        CheckRegularlyAsync(stoppingToken));

    private async Task CheckRegularlyAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                foreach (TrackedProject project in await projects.ListAsync(stoppingToken).ConfigureAwait(false))
                {
                    Enqueue(project.Source.Project, run: false);
                }

                if (options.CheckInterval is not { } interval)
                {
                    return;
                }

                await Task.Delay(interval, time, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task WorkAsync(ChannelReader<string> queue, string activity, Func<ProjectSource, CancellationToken, Task> work, CancellationToken stoppingToken)
    {
        try
        {
            await foreach (string project in queue.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    if (await projects.GetAsync(project, stoppingToken).ConfigureAwait(false) is { } tracked)
                    {
                        _activity[project] = activity;
                        await work(tracked.Source, stoppingToken).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogFailed(logger, ex, project);
                }
                finally
                {
                    _activity.TryRemove(project, out _);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task CheckAsync(ProjectSource source, CancellationToken cancellationToken)
    {
        string? commit = null, error;
        int found = 0;
        try
        {
            Place place = await PrepareAsync(source, cancellationToken).ConfigureAwait(false);
            commit = place.Commit;
            (found, error) = await importer.ImportAllAsync(source.Project, place.Version, place.Root, place.Directory, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ProjectException or IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
        }

        await projects.SetCheckedAsync(source.Project, time.GetUtcNow(), commit, found, error, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunAsync(ProjectSource source, CancellationToken cancellationToken)
    {
        string log = "";
        string? error;
        try
        {
            Place place = await PrepareAsync(source, cancellationToken).ConfigureAwait(false);
            LogRun(logger, source.Project, place.Version);
            RunOutcome outcome = await runner.RunAsync(source, place.Version, place.Directory, Path.Combine(DataFolder(source), "output"), cancellationToken).ConfigureAwait(false);
            (log, error) = (outcome.Log, outcome.Error);
            if (outcome.Report is { } report)
            {
                // It has uploaded the report itself, unless it could not reach the dashboard or is too old to know how.
                await importer.ImportAsync(source.Project, place.Version, "", place.Root, report, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is ProjectException or IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
        }

        await projects.SetRunAsync(source.Project, time.GetUtcNow(), error, log, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A project's files, ready to be read.</summary>
    private sealed record Place(string Root, string Directory, string Version, string? Commit);

    private async Task<Place> PrepareAsync(ProjectSource source, CancellationToken cancellationToken)
    {
        string root, version;
        string? commit = null;
        if (source.Kind == ProjectKind.Repository)
        {
            root = Path.Combine(DataFolder(source), "repository");
            (commit, version) = await git.UpdateAsync(source.Location, source.Branch, root, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            root = source.Location;
            if (options.ProjectFolders.Count > 0 && !options.ProjectFolders.Any(f => SafePath.Contains(f, root)))
            {
                throw new ProjectException("The dashboard's settings do not allow this folder any more.");
            }

            if (!Directory.Exists(root))
            {
                throw new ProjectException($"There is no folder {root} that the dashboard can read.");
            }

            version = FolderVersion.Of(root);
        }

        string? directory = source.Directory.Length == 0 ? root : SafePath.Find(root, source.Directory);
        return directory is not null && Directory.Exists(directory)
            ? new Place(root, directory, version, commit)
            : throw new ProjectException($"There is no folder {source.Directory} in it.");
    }

    // The name of a project can hold anything, so its folder is named by its hash.
    private string DataFolder(ProjectSource source) =>
        Path.Combine(options.ProjectData, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source.Project)))[..24]);

    internal static void DeleteFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        // Git writes its objects read-only, and Windows does not delete such files.
        foreach (string file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(folder, recursive: true);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Something unexpected went wrong with {Project}")]
    private static partial void LogFailed(ILogger logger, Exception exception, string project);

    [LoggerMessage(Level = LogLevel.Information, Message = "Running the mutation tests of {Project} {Version}")]
    private static partial void LogRun(ILogger logger, string project, string version);
}

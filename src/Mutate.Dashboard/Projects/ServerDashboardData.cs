namespace MutateNet.Dashboard;

/// <summary>What the pages read and ask for, straight from the database. The API for pages in a browser answers with it too.</summary>
internal sealed partial class ServerDashboardData(
    IReportStore reports, ReportQueries queries, ProjectStore projects, ProjectWorker worker, LiveRuns live, ApiKeyValidator keys, DashboardOptions options, TimeProvider time, ILogger<ServerDashboardData> logger) : IDashboardData
{
    private const int HistoryLimit = 200;

    private DashboardInfo Info => new(DashboardApp.Version, options.HighThreshold, options.LowThreshold, keys.HasAdminKeys, options.RunsEnabled);

    public async Task<HomeData> HomeAsync() => new(
        Info,
        await reports.ListProjectsAsync(CancellationToken.None).ConfigureAwait(false),
        [.. projects.List().Select(Show)],
        live.List());

    public async Task<ProjectData> ProjectAsync(string project, string? version)
    {
        IReadOnlyList<VersionSummary> versions = await reports.ListVersionsAsync(project, CancellationToken.None).ConfigureAwait(false);
        string? selected = versions.Any(v => v.Version == version) ? version : versions.Count > 0 ? versions[0].Version : null;
        return new ProjectData(
            Info, versions, selected,
            selected is null ? [] : await reports.GetHistoryAsync(project, selected, null, HistoryLimit, CancellationToken.None).ConfigureAwait(false),
            projects.Get(project) is { } added ? Show(added) : null,
            [.. live.List().Where(r => r.Run.Project == project)]);
    }

    public async Task<ReportData?> ReportAsync(string project, string version, string? module) =>
        await queries.LatestAsync(project, version, module is { Length: > 0 } ? module : null, CancellationToken.None).ConfigureAwait(false) is { } latest
            ? new ReportData(latest.UploadedAt, latest.Score.Score, latest.Modules)
            : null;

    public Task<IReadOnlyList<LiveRunView>> LiveRunsAsync() => Task.FromResult(live.List());

    public Task<LiveRunDetails?> LiveRunAsync(string id) => Task.FromResult(live.Get(id));

    public Task<ActionResult> AddAsync(string key, NewProject project) => Task.FromResult(Add(key, project));

    public Task<ActionResult> ActAsync(string key, string project, ProjectAction action) => Task.FromResult(Act(key, project, action));

    private ActionResult Add(string key, NewProject project)
    {
        if (Refusal(key) is { } refusal)
        {
            return refusal;
        }

        (ProjectSource? source, string? problem) = project.ToSource(options.ProjectFolders, time.GetUtcNow());
        if (source is null)
        {
            return new ActionResult(StatusCodes.Status400BadRequest, null, problem);
        }

        if (!projects.Add(source))
        {
            return new ActionResult(StatusCodes.Status409Conflict, null, $"There is a project {source.Project} already. Give this one another name, or remove that one first.");
        }

        LogAdded(logger, source.Project, source.Location);
        worker.Enqueue(source.Project, run: false);
        return new ActionResult(StatusCodes.Status201Created, source.Project, null);
    }

    private ActionResult Act(string key, string project, ProjectAction action)
    {
        if (Refusal(key) is { } refusal)
        {
            return refusal;
        }

        if (projects.Get(project) is not { } added)
        {
            return new ActionResult(StatusCodes.Status404NotFound, null, $"No project {project} was added to this dashboard.");
        }

        if (action == ProjectAction.Run && !options.RunsEnabled)
        {
            return new ActionResult(StatusCodes.Status403Forbidden, null, "This dashboard does not run mutation tests: its setting Runs:Enabled is off.");
        }

        bool later = action is ProjectAction.Check or ProjectAction.Run;
        string? busy = later ? worker.Enqueue(project, action == ProjectAction.Run) : worker.Remove(added.Source, action == ProjectAction.RemoveWithReports);
        if (busy is not null)
        {
            return new ActionResult(StatusCodes.Status409Conflict, null, $"{project} is busy ({busy}). Try again when that is done.");
        }

        LogAction(logger, action, project);
        return new ActionResult(later ? StatusCodes.Status202Accepted : StatusCodes.Status200OK, project, null);
    }

    private ActionResult? Refusal(string key) =>
        !keys.HasAdminKeys ? new ActionResult(StatusCodes.Status401Unauthorized, null, "This dashboard has no keys configured, so nobody can add projects. Set Dashboard:ApiKeys or Dashboard:AdminKeys.")
        : !keys.IsAdmin(key) ? new ActionResult(StatusCodes.Status401Unauthorized, null, "That key is missing or not one that may add or change projects.")
        : null;

    private AddedProject Show(TrackedProject added)
    {
        (ProjectSource s, ProjectState state) = added;
        return new AddedProject(s.Project, s.Kind == ProjectKind.Repository, s.Location, s.Branch, s.Directory, s.Arguments,
            state.CheckedAt, state.Commit, state.Reports, state.Error, state.RunAt, state.RunError, state.RunLog, worker.Activity(s.Project));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Added {Project} from {Location}")]
    private static partial void LogAdded(ILogger logger, string project, string location);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Action} asked for {Project}")]
    private static partial void LogAction(ILogger logger, ProjectAction action, string project);
}

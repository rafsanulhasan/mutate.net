using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>One upload's score, for the history chart. <paramref name="ScoringRule"/>: see <see cref="MutationScore"/>.</summary>
public sealed record ScorePoint(DateTimeOffset UploadedAt, string Module, double? Score, double? CoveredScore, int Killed, int Survived, int Timeout, int HitLimit, int CompileError, int NoCoverage, int Total, string ToolVersion, int Unconfirmed, int ScoringRule);

/// <summary>A project in the list, with its most recent upload's version, module and score.</summary>
public sealed record ProjectSummary(string Project, int Versions, int Uploads, DateTimeOffset LastUpload, string LatestVersion, string LatestModule, double? LatestScore);

/// <summary>A version (and module) of a project with its latest score.</summary>
public sealed record VersionSummary(string Version, string Module, double? Score, int Total, int Uploads, DateTimeOffset LastUpload);

/// <summary>What the pages need to know about the dashboard itself.</summary>
/// <param name="ToolVersion">Its version.</param>
/// <param name="High">A score at or above this is good.</param>
/// <param name="Low">A score below this is bad.</param>
/// <param name="CanAddProjects">Whether a key that may add projects is configured.</param>
/// <param name="CanRun">Whether the settings allow the dashboard to run mutation tests itself.</param>
public sealed record DashboardInfo(string ToolVersion, double High, double Low, bool CanAddProjects, bool CanRun);

/// <summary>A project someone added, as the pages show it.</summary>
/// <param name="Project">Its name.</param>
/// <param name="Repository">True for a git repository, false for a folder.</param>
/// <param name="Location">The folder or the repository's address.</param>
/// <param name="Branch">The branch or tag it follows; empty for the default branch, and for a folder.</param>
/// <param name="Directory">The folder inside it that is looked at; empty for all of it.</param>
/// <param name="Arguments">Arguments for its runs.</param>
/// <param name="CheckedAt">When the dashboard last looked for reports.</param>
/// <param name="Commit">The commit it looked at, for a repository.</param>
/// <param name="Reports">How many reports there were.</param>
/// <param name="Error">What went wrong, or null.</param>
/// <param name="RunAt">When its last run ended.</param>
/// <param name="RunError">Why its last run gave no report, or null.</param>
/// <param name="RunLog">The end of the last run's output.</param>
/// <param name="Activity">What the dashboard does with it at this moment, or null.</param>
public sealed record AddedProject(
    string Project, bool Repository, string Location, string Branch, string Directory, string Arguments,
    DateTimeOffset? CheckedAt, string? Commit, int Reports, string? Error,
    DateTimeOffset? RunAt, string? RunError, string? RunLog, string? Activity);

/// <summary>A request to add a project: a folder or a repository, and the rest if wanted.</summary>
public sealed record NewProject(string? Name, string? Folder, string? Repository, string? Branch, string? Directory, string? Arguments);

/// <summary>The home page's data.</summary>
public sealed record HomeData(DashboardInfo Dashboard, IReadOnlyList<ProjectSummary> Projects, IReadOnlyList<AddedProject> Added, IReadOnlyList<LiveRunView> Live);

/// <summary>A project page's data. Without versions and <paramref name="Added"/> there is no such project.</summary>
public sealed record ProjectData(DashboardInfo Dashboard, IReadOnlyList<VersionSummary> Versions, string? Selected, IReadOnlyList<ScorePoint> History, AddedProject? Added, IReadOnlyList<LiveRunView> Live);

/// <summary>A report page's data.</summary>
/// <param name="UploadedAt">When the report was uploaded.</param>
/// <param name="Score">Its score.</param>
/// <param name="Modules">The version's modules ("" for the report without one).</param>
public sealed record ReportData(DateTimeOffset UploadedAt, double? Score, IReadOnlyList<string> Modules);

/// <summary>What a person asked the dashboard to do came to this.</summary>
/// <param name="Status">An HTTP status.</param>
/// <param name="Project">The project, when it worked.</param>
/// <param name="Error">What is wrong, when it did not.</param>
public sealed record ActionResult(int Status, string? Project, string? Error);

/// <summary>What someone can ask for an added project.</summary>
public enum ProjectAction
{
    /// <summary>Look for new reports now.</summary>
    Check,

    /// <summary>Run its mutation tests.</summary>
    Run,

    /// <summary>Take it off the dashboard and keep its reports.</summary>
    Remove,

    /// <summary>Take it off the dashboard with its reports.</summary>
    RemoveWithReports,
}

/// <summary>Where a live run stands.</summary>
public enum LiveState
{
    /// <summary>It goes on.</summary>
    Running,

    /// <summary>It lost its connection a moment ago and may come back.</summary>
    Waiting,

    /// <summary>It never said goodbye.</summary>
    Lost,

    /// <summary>It ended.</summary>
    Ended,
}

/// <summary>A run that is going on or ended a while ago.</summary>
/// <param name="Run">What it said when it began.</param>
/// <param name="State">Where it stands.</param>
/// <param name="Phase">What it is doing.</param>
/// <param name="Done">Mutants tested so far.</param>
/// <param name="ToTest">Mutants that need testing; 0 until that is known.</param>
/// <param name="Counts">Every mutant by its verdict so far.</param>
/// <param name="ExitCode">The exit code, once it ended.</param>
/// <param name="ChangedAt">When it was last heard of.</param>
public sealed record LiveRunView(LiveRunStart Run, LiveState State, string Phase, int Done, int ToTest, LiveCounts Counts, int? ExitCode, DateTimeOffset ChangedAt)
{
    /// <summary>True while more may come.</summary>
    public bool Active => State is LiveState.Running or LiveState.Waiting;
}

/// <summary>A run and its results so far, newest last.</summary>
public sealed record LiveRunDetails(LiveRunView View, IReadOnlyList<LiveResult> Results);

/// <summary>News of a run: how it stands, and the results since the last news.</summary>
public sealed record LiveRunNews(LiveRunView View, IReadOnlyList<LiveResult> Results);

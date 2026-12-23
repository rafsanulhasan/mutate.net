using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>Where the dashboard keeps reports. Every upload is kept, so the score can be charted over time.</summary>
internal interface IReportStore
{
    /// <summary>Creates the storage if it does not exist yet.</summary>
    Task InitializeAsync(CancellationToken cancellationToken);

    /// <summary>Stores an upload and returns its id.</summary>
    Task<long> SaveAsync(ReportUpload upload, CancellationToken cancellationToken);

    /// <summary>The latest upload for a project, version and module (empty for none), or null.</summary>
    Task<StoredReport?> GetLatestAsync(string project, string version, string module, CancellationToken cancellationToken);

    /// <summary>The latest upload of each module (the empty module included) of a project's version.</summary>
    Task<IReadOnlyList<StoredReport>> GetLatestPerModuleAsync(string project, string version, CancellationToken cancellationToken);

    /// <summary>Scores of a version's uploads, oldest first; one module's when <paramref name="module"/> is set, else every module's.</summary>
    Task<IReadOnlyList<ScorePoint>> GetHistoryAsync(string project, string version, string? module, int limit, CancellationToken cancellationToken);

    /// <summary>Every project, most recently updated first.</summary>
    Task<IReadOnlyList<ProjectSummary>> ListProjectsAsync(CancellationToken cancellationToken);

    /// <summary>A project's versions and modules with their latest score, most recently updated first.</summary>
    Task<IReadOnlyList<VersionSummary>> ListVersionsAsync(string project, CancellationToken cancellationToken);
}

/// <summary>A report to store. <paramref name="Json"/> is the uploaded document, kept as sent.</summary>
internal sealed record ReportUpload(string Project, string Version, string Module, DateTimeOffset UploadedAt, MutationScore Score, string ToolVersion, string Json);

/// <summary>A stored report.</summary>
internal sealed record StoredReport(long Id, string Project, string Version, string Module, DateTimeOffset UploadedAt, MutationScore Score, string ToolVersion, string Json);

/// <summary>One upload's score, for the history chart.</summary>
internal sealed record ScorePoint(DateTimeOffset UploadedAt, string Module, double? Score, double? CoveredScore, int Killed, int Survived, int Timeout, int HitLimit, int CompileError, int NoCoverage, int Total, string ToolVersion);

/// <summary>A project in the list, with its most recent upload's version, module and score.</summary>
internal sealed record ProjectSummary(string Project, int Versions, int Uploads, DateTimeOffset LastUpload, string LatestVersion, string LatestModule, double? LatestScore);

/// <summary>A version (and module) of a project with its latest score.</summary>
internal sealed record VersionSummary(string Version, string Module, double? Score, int Total, int Uploads, DateTimeOffset LastUpload);

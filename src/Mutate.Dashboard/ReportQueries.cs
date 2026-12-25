using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>
/// Reads reports the way the API and the pages need them. A version without a module means the module-less report
/// when there is one, else every module's latest report merged into one.
/// </summary>
internal sealed class ReportQueries(IReportStore store)
{
    /// <summary>The store underneath.</summary>
    public IReportStore Store => store;

    /// <summary>The latest report of a version (or one module of it), or null when there is none.</summary>
    public async Task<LatestReport?> LatestAsync(string project, string version, string? module, CancellationToken cancellationToken)
    {
        StoredReport? single = await store.GetLatestAsync(project, version, module ?? "", cancellationToken).ConfigureAwait(false);
        if (single is not null)
        {
            IReadOnlyList<string> siblings = await ModulesAsync(project, version, cancellationToken).ConfigureAwait(false);
            return new LatestReport(single.Json, single.Score, single.UploadedAt, single.ToolVersion, siblings);
        }

        if (module is not null)
        {
            return null;
        }

        IReadOnlyList<StoredReport> parts = await store.GetLatestPerModuleAsync(project, version, cancellationToken).ConfigureAwait(false);
        if (parts.Count == 0)
        {
            return null;
        }

        string[] modules = [.. parts.Select(p => p.Module)];
        if (parts.Count == 1)
        {
            return new LatestReport(parts[0].Json, parts[0].Score, parts[0].UploadedAt, parts[0].ToolVersion, modules);
        }

        var reports = parts.Select(p => ReportUploadDocument.Read(System.Text.Encoding.UTF8.GetBytes(p.Json))).ToList();
        var sources = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach ((string projectPath, Dictionary<string, string> files) in reports.SelectMany(r => r.Sources))
        {
            sources[projectPath] = files;
        }

        StoredReport newest = parts.MaxBy(p => p.Id)!;
        var merged = new MutationReport
        {
            ToolVersion = newest.ToolVersion,
            StartedAt = reports.Min(r => r.Report.StartedAt),
            EndedAt = reports.Max(r => r.Report.EndedAt),
            Phases = [.. reports.SelectMany(r => r.Report.Phases)],
            Projects = [.. reports.SelectMany(r => r.Report.Projects)],
            Score = Sum(parts.Select(p => p.Score)),
            Coverage = ReportCoverage.Sum(reports.SelectMany(r => r.Report.Projects)),
        };
        string json = System.Text.Encoding.UTF8.GetString(ReportUploadDocument.ToUtf8Bytes(merged, sources));
        return new LatestReport(json, merged.Score, newest.UploadedAt, newest.ToolVersion, modules);
    }

    /// <summary>The latest score of a version (or module), from the stored counts only; null when there is no report.</summary>
    public async Task<MutationScore?> ScoreAsync(string project, string version, string? module, CancellationToken cancellationToken)
    {
        StoredReport? single = await store.GetLatestAsync(project, version, module ?? "", cancellationToken).ConfigureAwait(false);
        if (single is not null)
        {
            return single.Score;
        }

        if (module is not null)
        {
            return null;
        }

        IReadOnlyList<StoredReport> parts = await store.GetLatestPerModuleAsync(project, version, cancellationToken).ConfigureAwait(false);
        return parts.Count == 0 ? null : Sum(parts.Select(p => p.Score));
    }

    private async Task<IReadOnlyList<string>> ModulesAsync(string project, string version, CancellationToken cancellationToken) =>
        [.. (await store.GetLatestPerModuleAsync(project, version, cancellationToken).ConfigureAwait(false)).Select(p => p.Module)];

    /// <summary>Adds up counts.</summary>
    public static MutationScore Sum(IEnumerable<MutationScore> scores)
    {
        var total = default(MutationScore);
        foreach (MutationScore s in scores)
        {
            total = new MutationScore(
                total.Killed + s.Killed,
                total.Survived + s.Survived,
                total.Timeout + s.Timeout,
                total.HitLimit + s.HitLimit,
                total.NoCoverage + s.NoCoverage,
                total.CompileError + s.CompileError,
                total.RuntimeError + s.RuntimeError,
                total.Ignored + s.Ignored,
                total.Pending + s.Pending);
        }

        return total;
    }
}

/// <summary>A version's latest report. <paramref name="Modules"/> lists the version's modules ("" for the module-less report).</summary>
internal sealed record LatestReport(string Json, MutationScore Score, DateTimeOffset UploadedAt, string ToolVersion, IReadOnlyList<string> Modules);

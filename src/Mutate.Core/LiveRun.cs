namespace MutateNet.Core;

/// <summary>
/// What <c>mutate run --dashboard-live</c> and a dashboard say to each other over SignalR. Each update stands on its own:
/// the counts are the whole run's so far, so one that got lost on the way costs nothing but a moment.
/// </summary>
public static class LiveRun
{
    /// <summary>Where the dashboard listens, below its own address.</summary>
    public const string HubPath = "hubs/live";

    /// <summary>The method that begins a run, or takes it up again after a lost connection: <see cref="LiveRunStart"/>.</summary>
    public const string Start = "StartRun";

    /// <summary>The method that sends news: <see cref="LiveRunUpdate"/>.</summary>
    public const string Update = "UpdateRun";

    /// <summary>The method that ends a run: <see cref="LiveRunEnd"/>.</summary>
    public const string End = "EndRun";

    /// <summary>The most results in one update.</summary>
    public const int MaxResults = 100;
}

/// <summary>A run that begins.</summary>
/// <param name="Id">Made up by the run, and the same in everything it sends.</param>
/// <param name="Project">The project on the dashboard.</param>
/// <param name="Version">The branch, tag or commit.</param>
/// <param name="Module">The module, or null.</param>
/// <param name="ToolVersion">The version of mutate.net.</param>
/// <param name="StartedAt">When it started.</param>
public sealed record LiveRunStart(string Id, string Project, string Version, string? Module, string ToolVersion, DateTimeOffset StartedAt);

/// <summary>How far a run is.</summary>
/// <param name="Id">The run.</param>
/// <param name="Phase">What it is doing, such as "Building Shop.Tests.csproj".</param>
/// <param name="Done">Mutants tested so far.</param>
/// <param name="ToTest">Mutants that need testing; 0 until that is known.</param>
/// <param name="Counts">Every mutant by its verdict so far.</param>
/// <param name="Results">The verdicts since the last update, oldest first.</param>
public sealed record LiveRunUpdate(string Id, string Phase, int Done, int ToTest, LiveCounts Counts, IReadOnlyList<LiveResult> Results);

/// <summary>A run that ended.</summary>
/// <param name="Id">The run.</param>
/// <param name="ExitCode">The exit code of <c>mutate run</c>.</param>
public sealed record LiveRunEnd(string Id, int ExitCode);

/// <summary>Mutants by verdict. A run of an older version sends no unconfirmed ones and no scoring rule: see <see cref="MutationScore"/>.</summary>
public sealed record LiveCounts(int Killed, int Survived, int Timeout, int HitLimit, int NoCoverage, int CompileError, int RuntimeError, int Ignored, int Pending, int Unconfirmed, int ScoringRule)
{
    /// <summary>No mutants.</summary>
    public static LiveCounts None { get; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, MutationScore.StopsCount);

    /// <summary>The same counts as a score.</summary>
    public MutationScore ToScore() => new(Killed, Survived, Timeout, HitLimit, NoCoverage, CompileError, RuntimeError, Ignored, Pending, Unconfirmed, ScoringRule);

    /// <summary>The counts of a score.</summary>
    public static LiveCounts From(MutationScore score) =>
        new(score.Killed, score.Survived, score.Timeout, score.HitLimit, score.NoCoverage, score.CompileError, score.RuntimeError, score.Ignored, score.Pending, score.Unconfirmed, score.ScoringRule);
}

/// <summary>A mutant that was just tested.</summary>
/// <param name="Id">Its number in the run.</param>
/// <param name="File">The file, relative to its project.</param>
/// <param name="Line">The line, from 1.</param>
/// <param name="Mutator">The mutator's id.</param>
/// <param name="Description">What it changes.</param>
/// <param name="Status">The verdict: a <see cref="MutantStatus"/> by name.</param>
/// <param name="KillingTest">The test that failed, for a killed one.</param>
public sealed record LiveResult(int Id, string File, int Line, string Mutator, string Description, string Status, string? KillingTest);

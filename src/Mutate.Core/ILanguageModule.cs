namespace MutateNet.Core;

/// <summary>
/// One language's part of a run: it finds the code, generates mutants with stable keys and builds one
/// artifact that holds every mutant behind a runtime switch. The core never sees language-specific types.
/// </summary>
public interface ILanguageModule
{
    /// <summary>The language name used in reports, such as <c>csharp</c>.</summary>
    string Language { get; }

    /// <summary>Every mutator the module can apply.</summary>
    IReadOnlyList<MutatorDescriptor> Mutators { get; }

    /// <summary>Generates, places and compiles the mutants of one project.</summary>
    Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken);
}

/// <summary>What to mutate and where to write the mutated artifact.</summary>
/// <param name="ProjectPath">The project file to mutate.</param>
/// <param name="OutputDirectory">Where the mutated artifact is written.</param>
/// <param name="Filter">Which files and mutators take part.</param>
public sealed record MutationBuildRequest(string ProjectPath, string OutputDirectory, MutationFilter Filter)
{
    /// <summary>
    /// The id of the first mutant (C#). A solution run gives each project the ids after the previous project's, so
    /// mutated assemblies that a test project loads together share one control page without clashing.
    /// </summary>
    public int FirstMutantId { get; init; } = 1;

    /// <summary>
    /// The built test applications that hold architecture tests over the project (C#). Empty: no architecture mutants
    /// are made, since only such tests can kill them.
    /// </summary>
    public IReadOnlyList<string> ArchitectureTestApplications { get; init; } = [];

    /// <summary>How to choose among several target frameworks (C# and F#).</summary>
    public FrameworkSelection Frameworks { get; init; } = FrameworkSelection.Default;
}

/// <summary>Lines of the files that a glob matches, both ends included.</summary>
public sealed record FileLines(string Pattern, int First, int Last);

/// <summary>Limits a run to some files and mutators.</summary>
public sealed record MutationFilter
{
    /// <summary>Everything is mutated.</summary>
    public static MutationFilter All { get; } = new();

    /// <summary>Glob patterns of files to mutate, relative to the project directory. Empty means all files.</summary>
    public IReadOnlyList<string> IncludeFiles { get; init; } = [];

    /// <summary>Glob patterns of files to skip, relative to the project directory.</summary>
    public IReadOnlyList<string> ExcludeFiles { get; init; } = [];

    /// <summary>
    /// The lines of the files that patterns of <see cref="IncludeFiles"/> name; a pattern without an entry here takes the whole file. A mutant
    /// belongs to the line it starts on. The language modules make the mutants of the whole file; <see cref="MutantSuppressor"/> drops the others.
    /// </summary>
    public IReadOnlyList<FileLines> IncludeLines { get; init; } = [];

    /// <summary>The lines to skip in files that are not skipped as a whole.</summary>
    public IReadOnlyList<FileLines> ExcludeLines { get; init; } = [];

    /// <summary>
    /// C# and F#: methods whose calls get no mutants, nor their arguments: <c>*Log*</c>, <c>Console.Write*</c>, <c>*Exception.ctor</c>.
    /// </summary>
    public IReadOnlyList<string> IgnoreMethods { get; init; } = [];

    /// <summary>Mutator ids (or <c>group.*</c> prefixes) to skip.</summary>
    public IReadOnlyList<string> ExcludeMutators { get; init; } = [];

    /// <summary>
    /// Opt-in mutator ids (or <c>group.*</c> prefixes) to run on top of <see cref="Profile"/>. Exclusions still win.
    /// </summary>
    public IReadOnlyList<string> IncludeMutators { get; init; } = [];

    /// <summary>Which opt-in mutators run (C#): <see cref="MutatorProfile.Default"/> runs none of them.</summary>
    public MutatorProfile Profile { get; init; } = MutatorProfile.Default;

    /// <summary>
    /// Stryker.NET's mutation level (C#): when set, it picks the mutators instead of <see cref="Profile"/>. Null: the profile decides.
    /// </summary>
    public MutationLevel? Level { get; init; }

    /// <summary>
    /// C#: keep the mutants the equivalent-mutant filters would drop (those proven unable to change behaviour, such
    /// as <c>x * 1</c> → <c>x / 1</c>). False (default): they are not placed, only counted.
    /// </summary>
    public bool KeepEquivalent { get; init; }

    /// <summary>C#: equivalent-mutant filter ids (or <c>equivalent.*</c>) turned off, so their mutants are kept.</summary>
    public IReadOnlyList<string> DisabledEquivalentFilters { get; init; } = [];
}

/// <summary>The result of building one project's mutants.</summary>
public sealed record MutationBuildResult
{
    /// <summary>The project's name.</summary>
    public required string ProjectName { get; init; }

    /// <summary>The project file.</summary>
    public required string ProjectPath { get; init; }

    /// <summary>The language that produced the mutants.</summary>
    public required string Language { get; init; }

    /// <summary>All mutants, including those removed because they did not compile.</summary>
    public required IReadOnlyList<Mutant> Mutants { get; init; }

    /// <summary>
    /// The highest id in the artifact, for whatever counts by id. It is given when <see cref="Mutants"/> no longer has every mutant that was
    /// placed; 0 before.
    /// </summary>
    public int LastMutantId { get => field > 0 || Mutants.Count == 0 ? field : Mutants.Max(m => m.Id); init; }

    /// <summary>The mutated artifact (for C#, the assembly), or null when nothing could be built.</summary>
    public string? ArtifactPath { get; init; }

    /// <summary>Errors that stopped the build, if any.</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    /// <summary>Things the user should know that did not stop the build.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>
    /// The text of files that hold mutants but are not on disk (source-generator output), by their path in the
    /// report, so the reports can show them.
    /// </summary>
    public IReadOnlyDictionary<string, string> SourceTexts { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Mutants dropped because a filter proved them equivalent to the original code: they were neither placed nor
    /// tested, and do not count in the score.
    /// </summary>
    public IReadOnlyList<EquivalentMutant> EquivalentMutants { get; init; } = [];

    /// <summary>
    /// What the language module found in the code that leaves mutants out, besides the comments that <see cref="SuppressionComments"/> reads
    /// in every language: attributes, and another tool's comments.
    /// </summary>
    public IReadOnlyList<MutantExclusion> Exclusions { get; init; } = [];

    /// <summary>What is wrong with those.</summary>
    public IReadOnlyList<ExclusionProblem> ExclusionProblems { get; init; } = [];

    /// <summary>The mutants that are changed copies of the original assembly instead of being placed in <see cref="ArtifactPath"/>; null when there are none.</summary>
    public IAssemblyVariants? Variants { get; init; }

    /// <summary>How long each phase took.</summary>
    public required PhaseTimings Timings { get; init; }

    /// <summary>The target framework that was mutated, when the project has several.</summary>
    public string? TargetFramework { get; init; }

    /// <summary>The project's other target frameworks: code that only they compile has no mutants.</summary>
    public IReadOnlyList<string> OtherTargetFrameworks { get; init; } = [];

    /// <summary>True when the project was rebuilt from cached inputs rather than loaded through the build system.</summary>
    public bool LoadedFromCache { get; init; }
}

/// <summary>Memory allocated and CPU time used by this process so far; subtract two samples for a span.</summary>
/// <param name="AllocatedBytes">Bytes allocated on the managed heap (all threads).</param>
/// <param name="CpuTime">User and kernel CPU time of the process.</param>
public readonly record struct ResourceUse(long AllocatedBytes, TimeSpan CpuTime)
{
    /// <summary>The process's use so far.</summary>
    public static ResourceUse Now() => new(GC.GetTotalAllocatedBytes(), Environment.CpuUsage.TotalTime);

    /// <summary>The use between two samples.</summary>
    public static ResourceUse operator -(ResourceUse after, ResourceUse before) =>
        new(after.AllocatedBytes - before.AllocatedBytes, after.CpuTime - before.CpuTime);
}

/// <summary>A measured phase: how long it took and, when measured in process, what it allocated and the CPU it used.</summary>
public sealed record PhaseSample(string Name, TimeSpan Duration, ResourceUse? Use);

/// <summary>Durations of the phases of a build, for the report and for profiling.</summary>
public sealed class PhaseTimings
{
    private readonly List<PhaseSample> _samples = [];

    /// <summary>The recorded phases, in order.</summary>
    public IReadOnlyList<KeyValuePair<string, TimeSpan>> Phases => [.. _samples.Select(s => new KeyValuePair<string, TimeSpan>(s.Name, s.Duration))];

    /// <summary>The recorded phases with their allocations and CPU time, in order.</summary>
    public IReadOnlyList<PhaseSample> Samples => _samples;

    /// <summary>Records a phase.</summary>
    public void Add(string phase, TimeSpan duration, ResourceUse? use = null) => _samples.Add(new(phase, duration, use));

    /// <summary>Starts timing a phase; dispose the result to record it.</summary>
    public PhaseScope Measure(string phase) => new(this, phase, System.Diagnostics.Stopwatch.GetTimestamp(), ResourceUse.Now());

    /// <summary>Records a phase when disposed.</summary>
    public readonly struct PhaseScope(PhaseTimings owner, string phase, long start, ResourceUse before) : IDisposable
    {
        /// <inheritdoc />
        public void Dispose() => owner.Add(phase, System.Diagnostics.Stopwatch.GetElapsedTime(start), ResourceUse.Now() - before);
    }
}


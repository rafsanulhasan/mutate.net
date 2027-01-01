namespace MutateNet.Core;

/// <summary>Where a mutant sits in its source file. Lines and columns are 1-based.</summary>
public readonly record struct SourceLocation(int StartLine, int StartColumn, int EndLine, int EndColumn, int SpanStart, int SpanLength);

/// <summary>Describes one mutator: a single kind of code change with a stable id.</summary>
/// <param name="Id">Stable id such as <c>arith.plus-to-minus</c>, used in config, suppressions and reports.</param>
/// <param name="Group">The group the mutator belongs to, such as <c>arithmetic</c>.</param>
/// <param name="Description">A one-line description of the change.</param>
public sealed record MutatorDescriptor(string Id, string Group, string Description)
{
    /// <summary>
    /// The smallest profile that turns the mutator on: <see cref="MutatorProfile.Default"/> mutators always run (unless
    /// excluded); the others are opt-in, through <c>--mutator-profile</c> or <c>--include-mutator</c>.
    /// </summary>
    public MutatorProfile Profile { get; init; } = MutatorProfile.Default;

    /// <summary>
    /// True when the mutator only makes sense with a certain kind of test: no profile or level turns it on. It runs
    /// when <see cref="TestLibraryMutators"/> finds that kind of test, or when <c>--include-mutator</c> names it.
    /// </summary>
    public bool NeedsTestLibrary { get; init; }
}

/// <summary>How much a surviving mutant weighs.</summary>
public enum SurvivorSeverity
{
    /// <summary>It is only in the report files.</summary>
    Silent,

    /// <summary>It is a note.</summary>
    Suggestion,

    /// <summary>It is a warning, the default.</summary>
    Warning,

    /// <summary>It is an error, and the run fails.</summary>
    Error,
}

/// <summary>A single mutant in a source file, independent of the language it came from.</summary>
public sealed class Mutant
{
    /// <summary>The run-local id that activates this mutant at runtime.</summary>
    public required int Id { get => _id; init => _id = value; }

    private int _id;

    /// <summary>The same mutant with another id, for a report that holds the mutants of several runs.</summary>
    public Mutant WithId(int id)
    {
        var copy = (Mutant)MemberwiseClone();
        copy._id = id;
        return copy;
    }

    /// <summary>The stable id used for caching and incremental runs.</summary>
    public required MutantKey Key { get; init; }

    /// <summary>
    /// The target framework it was compiled for, when the project has several. The same change can have another verdict in
    /// another framework, so verdicts are stored for each.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? TargetFramework { get; set; }

    /// <summary>The mutator that produced it.</summary>
    public required string MutatorId { get; init; }

    /// <summary>A human-readable description of the change.</summary>
    public required string Description { get; init; }

    /// <summary>The source file, relative to the project directory where possible.</summary>
    public required string FilePath { get; init; }

    /// <summary>Location of the original code.</summary>
    public required SourceLocation Location { get; init; }

    /// <summary>The original code text.</summary>
    public required string OriginalText { get; init; }

    /// <summary>The replacement code text.</summary>
    public required string ReplacementText { get; init; }

    /// <summary>
    /// True when the mutant sits in code that runs once per process (a static constructor or a static field or
    /// property initializer). A warm test host has already run that code, so such a mutant needs a fresh host.
    /// </summary>
    public bool RunsOncePerProcess { get; init; }

    /// <summary>
    /// True when the coverage pass records the code that depends on this static mutant instead of the mutant's own code: every
    /// read of the static field it initializes. Only the tests that reach it are then run, in a fresh host, not every test.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool CoveredByReads { get; set; }

    /// <summary>
    /// True when only a process that has not run the code yet shows the mutant, though its tests run the code every time: one that keeps a
    /// static field from being filled when it is first needed. Also true for one that can leave tasks running after its tests
    /// (<see cref="LeftoverTasks"/>). The tests that reach it are run in a fresh host.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeedsFreshHost { get; init; }

    /// <summary>
    /// True in code that works with locks, atomic operations, shared collections or threads. What the mutant does there can depend on the
    /// moment at which threads meet, so when it survives it is tested once more with pauses (<see cref="PausedLook"/>).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool UsesThreads { get; init; }

    /// <summary>
    /// True for a static mutant: one whose code runs once per process, while the process starts or loads the code
    /// (C# static constructors, static initializers and module initializers; JavaScript top-level module code;
    /// Python import-time code; Go package-level variable initializers and <c>init</c> functions). Per-test coverage
    /// cannot attribute it, so it runs every test in a fresh process, or is ignored with <c>--ignore-static</c>.
    /// True when the language module found it so (<see cref="RunsOncePerProcess"/>) or when the coverage pass reached
    /// it only outside any test. Written to the report as <c>"static": true</c>, and left out when false.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Static { get => field || RunsOncePerProcess; set; }

    /// <summary>
    /// How the mutant was placed when not from source: <c>il</c> for a mutant placed in the compiled assembly's IL
    /// (code with no hand-written source, such as source-generator output); <c>architecture</c> for one that changes a
    /// type's metadata in a copy of the original assembly (<see cref="IAssemblyVariants"/>). Null for source mutants.
    /// </summary>
    public string? Origin { get; init; }

    /// <summary>The current outcome.</summary>
    public MutantStatus Status { get; set; }

    /// <summary>Why the mutant has its status, when that needs explaining (for example the compiler error).</summary>
    public string? StatusReason { get; set; }

    /// <summary>
    /// What stopped a mutant that did not end: <c>time limit</c>, <c>hit limit</c> (its own code ran too often), <c>loop watch</c> (other code
    /// did), <c>loop guard</c> (a loop or a method that calls itself did), <c>recursion</c> or
    /// <c>memory limit</c>. Null for every other outcome.
    /// </summary>
    public string? StoppedBy => Status switch
    {
        MutantStatus.Timeout => "time limit",
        MutantStatus.HitLimit when StatusReason?.Contains(MutantRunResult.EndlessRecursionReason, StringComparison.Ordinal) == true => "recursion",
        MutantStatus.HitLimit when StatusReason?.Contains(MutantRunResult.EndlessLoopReason, StringComparison.Ordinal) == true => "loop watch",
        MutantStatus.HitLimit when StatusReason?.Contains(MutantRunResult.LoopGuardReason, StringComparison.Ordinal) == true => "loop guard",
        MutantStatus.HitLimit when StatusReason?.Contains(MutantRunResult.MemoryLimitReason, StringComparison.Ordinal) == true => "memory limit",
        MutantStatus.HitLimit => "hit limit",
        _ => null,
    };

    /// <summary>
    /// True when the code or a setting leaves the mutant out (<see cref="MutantSuppressor"/>): it is <see cref="MutantStatus.Ignored"/>, and no
    /// verdict of an earlier run is kept for it, so that it is tested again once nothing leaves it out.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Suppressed { get; private set; }

    /// <summary>Leaves the mutant out, with what the report says about it.</summary>
    public void Suppress(string reason) => (Status, StatusReason, Suppressed) = (MutantStatus.Ignored, reason, true);

    /// <summary>How much it weighs when it survives, where <c>.editorconfig</c> says so; null for <see cref="SurvivorSeverity.Warning"/>, the default.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SurvivorSeverity? Severity { get; set; }

    /// <summary>True when the verdict came from the result cache instead of a test run.</summary>
    public bool Reused { get; set; }

    /// <summary>
    /// True when <c>--confirm-kills</c> ran the killing test on the original code and it passed there, so the mutant
    /// is what made it fail. Written to the report as <c>"killConfirmed": true</c>, and left out otherwise.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool KillConfirmed { get; set; }

    /// <summary>The test that killed the mutant (its full name), when one did.</summary>
    public string? KillingTest { get; set; }

    /// <summary>How many tests reach the mutant, once the coverage pass has run.</summary>
    public int? CoveringTests { get; set; }

    /// <summary>How long the tests ran against the mutant, in milliseconds, once they have.</summary>
    public double? TestMilliseconds { get; set; }
}

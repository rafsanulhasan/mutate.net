using System.IO.MemoryMappedFiles;

namespace MutateNet.Mtp;

/// <summary>
/// The runner's side of the control file a mutated assembly maps when <c>MUTATE_CONTROL_FILE</c> names it.
/// One page per test host: the runner sets the active mutant and reads hits between test runs, and the host
/// never restarts. The layout matches <c>MutateNet.Runtime.MutantControl</c> (4-byte ints, little-endian on every
/// platform .NET runs on): magic, active id, capture flag, mutant count, hit limit, the active mutant's hits, why
/// the run stopped, flags (<see cref="Pauses"/>, and the watch flag); then one hit counter per mutant id, and one per guard (<see cref="LoopGuards"/>).
/// </summary>
public sealed class ControlPage : IDisposable
{
    /// <summary>The environment variable the runtime reads the control file path from.</summary>
    public const string EnvironmentVariable = "MUTATE_CONTROL_FILE";

    internal const int Magic = 0x4D555432;
    internal const int HeaderSize = 32;
    private const int MagicOffset = 0;
    private const int ActiveOffset = 4;
    private const int CaptureOffset = 8;
    private const int CountOffset = 12;
    private const int HitLimitOffset = 16;
    private const int ActiveHitsOffset = 20;
    private const int StopReasonOffset = 24;
    private const int FlagsOffset = 28;
    private const int Watch = 1;

    private readonly MemoryMappedFile _file;
    private readonly MemoryMappedViewAccessor _view;
    private readonly int _mutantCount;
    private readonly int _slots;

    private ControlPage(string path, MemoryMappedFile file, MemoryMappedViewAccessor view, int mutantCount, int slots)
    {
        Path = path;
        _file = file;
        _view = view;
        _mutantCount = mutantCount;
        _slots = slots;
    }

    /// <summary>The control file's path, to pass to the test host in <see cref="EnvironmentVariable"/>.</summary>
    public string Path { get; }

    /// <summary>Creates (or overwrites) a control file sized for <paramref name="mutantCount"/> mutants, with no mutant active.</summary>
    public static ControlPage Create(string path, int mutantCount) => Create(path, mutantCount, mutantCount);

    /// <summary>As above, with counters up to <paramref name="slots"/>: those above the mutants' ids belong to guards.</summary>
    internal static ControlPage Create(string path, int mutantCount, int slots)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(mutantCount);
        ArgumentOutOfRangeException.ThrowIfLessThan(slots, mutantCount);
        long size = HeaderSize + (((long)slots + 1) * sizeof(int));
        // The test host maps the same file, so share it both ways.
        var stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        stream.SetLength(size);
        MemoryMappedFile file = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false);
        MemoryMappedViewAccessor view = file.CreateViewAccessor(0, size, MemoryMappedFileAccess.ReadWrite);
        var page = new ControlPage(path, file, view, mutantCount, slots);
        page.Write(CountOffset, slots);
        // The magic goes last: the runtime rejects a page until it is set.
        page.Write(MagicOffset, Magic);
        return page;
    }

    // The host sees the writes in the order they were made.
    private void Write(long offset, int value)
    {
        _view.Write(offset, value);
        Interlocked.MemoryBarrier();
    }

    /// <summary>The active mutant id (0 = none).</summary>
    public int ActiveMutant
    {
        get => _view.ReadInt32(ActiveOffset);
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, _mutantCount);
            Write(ActiveOffset, value);
        }
    }

    /// <summary>
    /// Makes <paramref name="mutantId"/> the active mutant with a fresh hit count. Once its code is reached more than
    /// <paramref name="hitLimit"/> times (0: no limit), the runtime sets <see cref="HitLimitReached"/> and throws.
    /// </summary>
    public void Activate(int mutantId, int hitLimit) => Activate(mutantId, hitLimit, Pauses.None);

    /// <summary>As above, with <paramref name="pauses"/> where the mutant is.</summary>
    internal void Activate(int mutantId, int hitLimit, Pauses pauses)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(hitLimit);
        // Off first, so no hit of the previous mutant lands in the new count.
        ActiveMutant = 0;
        StopWatching();
        Write(HitLimitOffset, hitLimit);
        Write(ActiveHitsOffset, 0);
        Write(StopReasonOffset, 0);
        Write(FlagsOffset, (int)pauses);
        ActiveMutant = mutantId;
    }

    /// <summary>
    /// Counts the hits of every mutant's code from now on, and stops the run once one goes past its limit in
    /// <paramref name="limits"/> (by mutant id, then by guard). For a run that takes too long: a loop that is endless now need not hold the active mutant.
    /// </summary>
    internal void StartWatching(IReadOnlyList<int> limits)
    {
        // The counters start below zero, so that the runtime only has to look for one that is not.
        for (int i = 0; i <= _slots; i++)
        {
            Write(HeaderSize + ((long)i * sizeof(int)), -limits[i]);
        }

        Write(FlagsOffset, _view.ReadInt32(FlagsOffset) | Watch);
        Write(CaptureOffset, 1);
    }

    /// <summary>Ends <see cref="StartWatching"/>.</summary>
    internal void StopWatching()
    {
        int flags = _view.ReadInt32(FlagsOffset);
        if ((flags & Watch) != 0)
        {
            Write(CaptureOffset, 0);
            Write(FlagsOffset, flags & ~Watch);
        }
    }

    /// <summary>The hit limit of the active mutant; 0 for none.</summary>
    internal int HitLimit => _view.ReadInt32(HitLimitOffset);

    /// <summary>Lowers the hit limit to what the active mutant is past already, so that its next hit stops it.</summary>
    internal void EndLoop() => Write(HitLimitOffset, 1);

    /// <summary>True when the active mutant went past its hit limit since <see cref="Activate(int, int)"/>.</summary>
    public bool HitLimitReached => StopReason != HitLimitCause.None;

    /// <summary>What made the runtime stop the active mutant since <see cref="Activate(int, int)"/>.</summary>
    internal HitLimitCause StopReason => (HitLimitCause)_view.ReadInt32(StopReasonOffset);

    /// <summary>How many times the active mutant's code was reached since <see cref="Activate(int, int)"/> (stops at the limit).</summary>
    public int ActiveHits => _view.ReadInt32(ActiveHitsOffset);

    /// <summary>Clears the hits and starts recording which mutants the code under test reaches, and how often.</summary>
    public void StartCoverage()
    {
        for (long i = 0; i <= _slots; i++)
        {
            Write(HeaderSize + (i * sizeof(int)), 0);
        }

        Write(CaptureOffset, 1);
    }

    /// <summary>Stops recording and returns the ids of the mutants reached since <see cref="StartCoverage"/>, ascending.</summary>
    public int[] StopCoverage()
    {
        Write(CaptureOffset, 0);
        return ReadHits();
    }

    /// <summary>The ids of the mutants recorded so far, ascending, without stopping the capture.</summary>
    public int[] ReadHits()
    {
        int[] counts = ReadHitCounts();
        var result = new List<int>();
        for (int i = 1; i <= _mutantCount; i++)
        {
            if (counts[i] != 0)
            {
                result.Add(i);
            }
        }

        return [.. result];
    }

    /// <summary>How many times each mutant was reached since <see cref="StartCoverage"/>, indexed by mutant id (index 0 is unused); those of the guards follow.</summary>
    public int[] ReadHitCounts()
    {
        var counts = new int[_slots + 1];
        _view.ReadArray(HeaderSize, counts, 0, counts.Length);
        return counts;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _view.Dispose();
        _file.Dispose();
    }
}

/// <summary>What stopped a mutant; the numbers are those the runtime writes.</summary>
internal enum HitLimitCause
{
    /// <summary>Nothing did.</summary>
    None,

    /// <summary>Its code ran more often than its hit limit allows.</summary>
    Hits,

    /// <summary>Its code called itself until the stack was almost full.</summary>
    Stack,

    /// <summary>The code of another mutant ran more often than its limit allows.</summary>
    Watch,

    /// <summary>A loop, or a method that calls itself, ran more often than its limit allows.</summary>
    Guard,

    /// <summary>The process took more memory than its limit allows. Never on the page: mutate.net sees it from outside.</summary>
    Memory,
}

/// <summary>Whether threads pause where the active mutant is (flags of the control page, see <c>MutantControl.Pause</c>).</summary>
[Flags]
internal enum Pauses
{
    /// <summary>They do not.</summary>
    None = 0,

    /// <summary>They do, and then run the mutant.</summary>
    AtMutant = 2,

    /// <summary>They do, and then run the original code.</summary>
    AtOriginal = 2 | 4,
}

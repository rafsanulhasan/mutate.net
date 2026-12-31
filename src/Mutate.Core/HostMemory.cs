using System.Globalization;

namespace MutateNet.Core;

/// <summary>Thrown when the system keeps ending test processes because the machine (or the container) has no memory left.</summary>
public sealed class NotEnoughMemoryException(string message) : Exception(message);

/// <summary>
/// Shares the memory of the machine, or of the container, among the warm test processes of a run. Each pool of processes
/// asks before it starts one, and ends its idle ones when another pool has none and there is no room. Without it, a run
/// with little memory ends without a word: Linux picks the process with the most memory, which is mutate.net.
/// </summary>
public sealed class HostMemory
{
    private const long Megabyte = 1024 * 1024;

    /// <summary>What a test process is taken to need until one has run its first tests.</summary>
    private const long FirstGuess = 150 * Megabyte;

    /// <summary>A process with less has only just started.</summary>
    private const long JustStarted = 64 * Megabyte;

    /// <summary>What a test process may always take where the machine has enough.</summary>
    private const long LeastLimit = 2048 * Megabyte;

    /// <summary>How many processes tell what the next one needs.</summary>
    private const int Remembered = 32;

    /// <summary>How long no process must be lost until one more may run at once again.</summary>
    private static readonly TimeSpan s_untilOneMore = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan s_betweenLooks = TimeSpan.FromMilliseconds(250);

    /// <summary>How long it takes at least until another process goes from one pool to another: each move costs a start.</summary>
    private static readonly TimeSpan s_betweenMoves = TimeSpan.FromSeconds(1);

    private readonly Func<MemoryUse> _memory;
    private readonly Func<int, long> _workingSet;
    private readonly Func<long?> _kills;
    private readonly Action<int> _endFirst;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly List<Pool> _pools = [];
    // The most that each of the last processes took, by process id, and the ids in the order in which they came.
    private readonly Dictionary<int, long> _sizes = [];
    private readonly Queue<int> _seen = [];
    private long? _killsSeen;
    private int _starting;
    private int _most = int.MaxValue;
    private long _looked;
    private bool _short;
    private long _moved;
    private long _limited;

    /// <summary>Watches the memory of this machine.</summary>
    public HostMemory()
        : this(MachineLoad.Memory, MachineLoad.MemoryOf, MachineLoad.OutOfMemoryKills, MachineLoad.EndFirst, TimeProvider.System)
    {
    }

    internal HostMemory(Func<MemoryUse> memory, Func<int, long> workingSet, Func<long?> kills, Action<int> endFirst, TimeProvider time)
    {
        (_memory, _workingSet, _kills, _endFirst, _time) = (memory, workingSet, kills, endFirst, time);
        _killsSeen = kills();
        _looked = time.GetTimestamp() - time.TimestampFrequency;
        _moved = _looked;
    }

    /// <summary>
    /// Told once, with the number of test processes there are, when memory allows no more of them. A run is then slower than its
    /// concurrency promises.
    /// </summary>
    public Action<int>? Limited { get; set; }

    /// <summary>Test processes that run now, in every pool.</summary>
    public int Running
    {
        get
        {
            lock (_lock)
            {
                return _pools.Sum(p => p.Processes.Count);
            }
        }
    }

    /// <summary>Adds a pool. <paramref name="endIdle"/> ends one of its idle processes, and is false when there is none.</summary>
    public Pool Join(Func<Task<bool>> endIdle)
    {
        ArgumentNullException.ThrowIfNull(endIdle);
        var pool = new Pool(this, endIdle);
        lock (_lock)
        {
            _pools.Add(pool);
        }

        return pool;
    }

    /// <summary>How many processes that need <paramref name="each"/> bytes fit beside what runs now; at least 1.</summary>
    public static int ProcessesThatFit(long each) => ProcessesThatFit(MachineLoad.Memory(), each);

    internal static int ProcessesThatFit(MemoryUse memory, long each) =>
        memory.Total <= 0 ? int.MaxValue : (int)Math.Clamp((memory.Total - memory.Used - Reserve(memory.Total)) / each, 1, int.MaxValue);

    /// <summary>What a test process has now, in bytes; 0 when it has ended.</summary>
    public static long Of(int processId) => MachineLoad.MemoryOf(processId);

    /// <summary>The most that a test process had so far, in bytes; 0 when it has ended.</summary>
    public static long PeakOf(int processId) => MachineLoad.PeakMemoryOf(processId);

    /// <summary>
    /// How large a test process may get with a mutant, when it took <paramref name="peak"/> bytes at most without one: four times that,
    /// and at least 2 GB (a quarter of the memory on a small machine). A mutant can fill any memory in seconds. The system then ends test
    /// processes, those of other mutants too, or makes the whole machine slow.
    /// </summary>
    public static long LimitFor(long peak) => LimitFor(peak, MachineLoad.Memory().Total);

    internal static long LimitFor(long peak, long total) =>
        Math.Max(4 * peak, total > 0 ? Math.Min(LeastLimit, total / 4) : LeastLimit);

    /// <inheritdoc cref="MachineLoad.EndFirst(int)"/>
    public static void EndFirst(int processId) => MachineLoad.EndFirst(processId);

    /// <summary>True when there is so little memory that what a build leaves running for the next one is in the way of the tests.</summary>
    public static bool IsLittle() => IsLittle(MachineLoad.Memory());

    internal static bool IsLittle(MemoryUse memory) => memory.Total is > 0 and < 4000 * Megabyte;

    /// <summary>What to tell at the start of a run on a machine with very little memory; null when there is enough.</summary>
    public static string? Warning() => Warning(MachineLoad.Memory());

    internal static string? Warning(MemoryUse memory) => memory.Total is > 0 and < 900 * Megabyte
        ? string.Create(CultureInfo.InvariantCulture, $"note: only {memory.Total / Megabyte} MB of memory here. mutate.net needs about 1 GB for a small project, and more for a large one; the system may end it without a message.")
        : null;

    /// <summary>
    /// What a test process needs: as much as three quarters of the last ones took at most. Not the largest of all: a mutant that fills
    /// the memory would keep the others from running for the rest of the run.
    /// </summary>
    private long Estimate
    {
        get
        {
            long[] sizes = [.. _sizes.Values.Where(s => s >= JustStarted).Order()];
            return sizes.Length == 0 ? FirstGuess : sizes[(sizes.Length - 1) * 3 / 4];
        }
    }

    private void Remember(int processId, long size)
    {
        if (_sizes.TryAdd(processId, size))
        {
            _seen.Enqueue(processId);
            if (_seen.Count > Remembered)
            {
                _sizes.Remove(_seen.Dequeue());
            }
        }
        else if (size > _sizes[processId])
        {
            _sizes[processId] = size;
        }
    }

    /// <summary>What stays free: the processes that run go on growing a little, and so does everything else.</summary>
    private static long Reserve(long total) => Math.Min(total / 10, 512 * Megabyte);

    /// <summary>True when the processes that run leave less than what should stay free. Looks at most a few times a second.</summary>
    private bool IsShort()
    {
        lock (_lock)
        {
            if (_time.GetElapsedTime(_looked) < s_betweenLooks)
            {
                return _short;
            }

            _looked = _time.GetTimestamp();
            MemoryUse memory = _memory();
            return _short = memory.Total > 0 && memory.Total - memory.Used < Reserve(memory.Total);
        }
    }

    /// <summary>Counts a process in when there is room for it.</summary>
    private bool TryEnter()
    {
        lock (_lock)
        {
            int[] running = [.. _pools.SelectMany(p => p.Processes)];
            if (_most < int.MaxValue && _time.GetElapsedTime(_limited) >= s_untilOneMore)
            {
                _most++;
                _limited = _time.GetTimestamp();
            }

            if (running.Length + _starting >= _most)
            {
                TellLimited(running.Length + _starting);
                return false;
            }

            MemoryUse memory = _memory();
            if (memory.Total > 0)
            {
                long[] sizes = [.. running.Select(_workingSet)];
                for (int i = 0; i < running.Length; i++)
                {
                    Remember(running[i], sizes[i]);
                }

                // A process that has only just started will grow to the size of the others.
                long each = Estimate;
                long toCome = sizes.Sum(s => Math.Max(0, each - s)) + (_starting * each);
                if (memory.Total - memory.Used - Reserve(memory.Total) - toCome < each)
                {
                    TellLimited(running.Length + _starting);
                    return false;
                }
            }

            _starting++;
            return true;
        }
    }

    private void TellLimited(int processes)
    {
        Limited?.Invoke(Math.Max(1, processes));
        Limited = null;
    }

    private async Task EnterAsync(Pool pool, CancellationToken cancellationToken)
    {
        while (!TryEnter())
        {
            Pool[] others;
            lock (_lock)
            {
                others = [.. _pools.Where(p => p != pool && p.Processes.Count > 0)];
                if (others.Length == 0)
                {
                    // One process there has to be, room or not.
                    _starting++;
                    return;
                }
            }

            bool ended = false;
            foreach (Pool other in others)
            {
                if (await other.EndIdle().ConfigureAwait(false))
                {
                    ended = true;
                    break;
                }
            }

            if (!ended)
            {
                // They are all at work, and each gives its process back when it is done.
                await Task.Delay(TimeSpan.FromMilliseconds(100), _time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Has a pool that has idle processes, and more than one, end one of them for <paramref name="pool"/>, whose processes are all at
    /// work. Otherwise the pool that started first keeps the memory while the other one does all of the work with a single process.
    /// </summary>
    private async Task<bool> TryMoveAsync(Pool pool)
    {
        Pool[] others;
        lock (_lock)
        {
            if (_time.GetElapsedTime(_moved) < s_betweenMoves)
            {
                return false;
            }

            others = [.. _pools.Where(p => p != pool && p.Processes.Count > 1).OrderByDescending(p => p.Processes.Count)];
        }

        foreach (Pool other in others)
        {
            if (await other.EndIdle().ConfigureAwait(false))
            {
                lock (_lock)
                {
                    _moved = _time.GetTimestamp();
                }

                return TryEnter();
            }
        }

        return false;
    }

    /// <summary>
    /// True when the system ended a process for its memory since the last time this was asked. From then on fewer run at
    /// once.
    /// </summary>
    private bool LostOne()
    {
        lock (_lock)
        {
            bool lost = _kills() > _killsSeen;
            if (lost)
            {
                // One at a time: several can go at once, and each is asked about.
                _killsSeen++;
                _most = Math.Max(1, Math.Min(_most, _pools.Sum(p => p.Processes.Count) + _starting) - 1);
                _limited = _time.GetTimestamp();
            }

            return lost;
        }
    }

    /// <summary>What to tell when even one process does not fit.</summary>
    public NotEnoughMemoryException NotEnough()
    {
        MemoryUse memory = _memory();
        return new NotEnoughMemoryException(string.Create(CultureInfo.InvariantCulture,
            $"Not enough memory: the system ended test processes again and again, also with only {_most} at a time. There are {memory.Total / Megabyte} MB, and a test process takes about {Estimate / Megabyte} MB beside mutate.net itself. Give the machine or the container more memory, or test less at once with --concurrency 1."));
    }

    /// <summary>The processes of one test project.</summary>
    public sealed class Pool
    {
        private readonly HostMemory _memory;

        internal Pool(HostMemory memory, Func<Task<bool>> endIdle)
        {
            _memory = memory;
            EndIdle = endIdle;
        }

        internal Func<Task<bool>> EndIdle { get; }

        internal HashSet<int> Processes { get; } = [];

        /// <summary>
        /// Asks to start a process; false when there is no room, not even after an idle process of a pool with several has ended. The first of a pool (<paramref name="first"/>) gets its place in
        /// the end: idle processes of other pools make room for it, or it waits until some are idle.
        /// Follow it with <see cref="Started"/> or <see cref="Failed"/>.
        /// </summary>
        public async Task<bool> MayStartAsync(bool first, CancellationToken cancellationToken)
        {
            if (!first)
            {
                return _memory.TryEnter() || await _memory.TryMoveAsync(this).ConfigureAwait(false);
            }

            await _memory.EnterAsync(this, cancellationToken).ConfigureAwait(false);
            return true;
        }

        /// <summary>Counts a process in that has to start in any case.</summary>
        public void Starting()
        {
            lock (_memory._lock)
            {
                _memory._starting++;
            }
        }

        /// <summary>The process runs. Should memory run out all the same, it goes before mutate.net does.</summary>
        public void Started(int processId)
        {
            lock (_memory._lock)
            {
                _memory._starting--;
                Processes.Add(processId);
            }

            _memory._endFirst(processId);
        }

        /// <summary>The process did not start.</summary>
        public void Failed()
        {
            lock (_memory._lock)
            {
                _memory._starting--;
            }
        }

        /// <summary>The process has ended.</summary>
        public void Ended(int processId)
        {
            lock (_memory._lock)
            {
                Processes.Remove(processId);
            }
        }

        /// <summary>True when an idle process of this pool should end instead of waiting for work: memory is short, and it has another.</summary>
        public bool ShouldEndIdle()
        {
            lock (_memory._lock)
            {
                return Processes.Count > 1 && _memory.IsShort();
            }
        }

        /// <inheritdoc cref="HostMemory.LostOne"/>
        public bool LostOne() => _memory.LostOne();

        /// <inheritdoc cref="HostMemory.NotEnough"/>
        public NotEnoughMemoryException NotEnough() => _memory.NotEnough();
    }
}

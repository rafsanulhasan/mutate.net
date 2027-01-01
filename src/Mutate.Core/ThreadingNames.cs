namespace MutateNet.Core;

/// <summary>Names of .NET types that code uses where several threads work on the same thing (<see cref="Mutant.UsesThreads"/>).</summary>
public static class ThreadingNames
{
    // Not Task or CancellationToken: nearly all asynchronous code has them, and most of it shares nothing.
    private static readonly HashSet<string> s_types = new(StringComparer.Ordinal)
    {
        "Interlocked", "Volatile", "Monitor", "Lock", "SpinLock", "SpinWait", "Semaphore", "SemaphoreSlim", "Mutex", "ReaderWriterLock", "ReaderWriterLockSlim",
        "Barrier", "CountdownEvent", "ManualResetEvent", "ManualResetEventSlim", "AutoResetEvent", "Thread", "ThreadPool", "Parallel", "ImmutableInterlocked",
        "ConcurrentDictionary", "ConcurrentQueue", "ConcurrentStack", "ConcurrentBag", "BlockingCollection",
    };

    /// <summary>Whether <paramref name="name"/>, without namespace and type arguments, is one of them.</summary>
    public static bool Contains(string name) => s_types.Contains(name);
}

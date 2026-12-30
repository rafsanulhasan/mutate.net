namespace MutateNet.Cli;

/// <summary>
/// Gives the tool's unused memory back while it waits for tests that run in other processes. The garbage collector would
/// leave it until there is far more: it goes by the size of the processor's cache, and the memory belongs to the tests.
/// Not for C# and F#, where the tool itself compiles.
/// </summary>
internal sealed class LeanMemory : IAsyncDisposable
{
    /// <summary>How much is allocated before it is worth a collection, which takes about 10 ms.</summary>
    internal const long Worth = 8 << 20;

    private readonly CancellationTokenSource _stop = new();
    private readonly Task _watching;

    /// <summary>Starts to watch.</summary>
    /// <param name="every">How often to look.</param>
    public LeanMemory(TimeSpan every) => _watching = WatchAsync(every);

    /// <summary>How often it has collected.</summary>
    internal int Collections { get; private set; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _watching.ConfigureAwait(false);
        _stop.Dispose();
    }

    private async Task WatchAsync(TimeSpan every)
    {
        using var timer = new PeriodicTimer(every);
        long before = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                if (GC.GetTotalAllocatedBytes() - before >= Worth)
                {
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                    before = GC.GetTotalAllocatedBytes();
                    Collections++;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The run is over.
        }
    }
}

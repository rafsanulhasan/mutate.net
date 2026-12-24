using System.Threading;

namespace MutateNet.Testing;

/// <summary>
/// A caller's context, such as a desktop app's, that counts the work sent back to it. An await with
/// <c>ConfigureAwait(false)</c> sends none; one with <c>ConfigureAwait(true)</c>, or without <c>ConfigureAwait</c>, sends the code
/// after it when its task is still running.
/// </summary>
/// <remarks>
/// The work runs on the thread pool with this context as the current one. Unlike a real user interface it does not
/// wait for a thread of its own, so a caller that blocks cannot deadlock a test: check <see cref="Posts"/> instead.
/// </remarks>
public sealed class CountingContext : SynchronizationContext
{
    private int _posts;

    /// <summary>How many times work was sent to the context.</summary>
    public int Posts => Volatile.Read(ref _posts);

    /// <summary>Whether the code that asks runs on this context.</summary>
    public bool IsCurrent => Current == this;

    /// <summary>Calls a method on this context, and puts the caller's own context back when it returns.</summary>
    /// <returns>What the method returns: for an async method the task, which may still be running.</returns>
    public T Call<T>(Func<T> method)
    {
        if (method is null)
        {
            throw new ArgumentNullException(nameof(method));
        }

        SynchronizationContext? before = Current;
        SetSynchronizationContext(this);
        try
        {
            return method();
        }
        finally
        {
            SetSynchronizationContext(before);
        }
    }

    /// <summary>Calls a method on this context, and puts the caller's own context back when it returns.</summary>
    public void Call(Action method)
    {
        if (method is null)
        {
            throw new ArgumentNullException(nameof(method));
        }

        Call(() =>
        {
            method();
            return true;
        });
    }

    /// <summary>Counts the work and runs it on the thread pool, on this context.</summary>
    public override void Post(SendOrPostCallback d, object? state)
    {
        Interlocked.Increment(ref _posts);
        ThreadPool.QueueUserWorkItem(_ => Call(() => d(state)));
    }

    /// <summary>Runs the work at once, on this context. It is not counted: an await never does this.</summary>
    public override void Send(SendOrPostCallback d, object? state) => Call(() => d(state));

    /// <summary>The context itself, so that a copy counts too.</summary>
    public override SynchronizationContext CreateCopy() => this;
}

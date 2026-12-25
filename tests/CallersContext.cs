namespace MutateNet.Testing;

/// <summary>
/// Checks that library code never comes back to its caller's context. Work after an await only goes there when the task
/// was still running and the code was on the context, so a stand-in the library calls returns a task that is not finished yet:
/// <see cref="Unfinished{T}"/> for a method that leaves the context at its start (OffContext), <see cref="Later{T}"/> for one
/// that has <c>ConfigureAwait(false)</c> at every await, which puts the context back in place for the next of them.
/// </summary>
internal sealed class CallersContext
{
    private readonly CountingContext _context = new();

    /// <summary>Puts this context in place for the code that goes on after this call.</summary>
    public void Enter() => SynchronizationContext.SetSynchronizationContext(_context);

    /// <summary>A task that ends in a moment, seen on this context.</summary>
    public Task<T> Later<T>(T value)
    {
        Enter();
        return Unfinished(value);
    }

    /// <summary>A task that ends in a moment.</summary>
    public static async Task<T> Unfinished<T>(T value)
    {
        await Task.Delay(15).ConfigureAwait(false);
        return value;
    }

    /// <summary>A task that ends in a moment, seen on this context.</summary>
    public Task Later() => Later(true);

    /// <summary>Calls <paramref name="method"/> on the context, waits for it and checks that nothing came back to the context.</summary>
    public async Task<T> CheckAsync<T>(Func<Task<T>> method)
    {
        T result = await _context.Call(method);
        Assert.Equal(0, _context.Posts);
        return result;
    }

    /// <summary>Calls <paramref name="method"/> on the context, waits for it and checks that nothing came back to the context.</summary>
    public async Task CheckAsync(Func<Task> method)
    {
        await _context.Call(method);
        Assert.Equal(0, _context.Posts);
    }

    /// <summary>As above, for a <paramref name="method"/> that fails with a <typeparamref name="TException"/>.</summary>
    public async Task ThrowsAsync<TException>(Func<Task> method)
        where TException : Exception
    {
        // Assert.ThrowsAsync awaits on the context itself, so it stays outside.
        await Assert.ThrowsAnyAsync<TException>(() => _context.Call(method));
        Assert.Equal(0, _context.Posts);
    }
}

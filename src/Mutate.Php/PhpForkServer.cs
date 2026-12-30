using System.Text.Json;
using System.Text.Json.Nodes;
using MutateNet.Tree;

namespace MutateNet.Php;

/// <summary>
/// The one PHP process that forks for each mutant. It answers as many requests side by side as it gets; its forks share
/// the memory of what it has loaded.
/// </summary>
internal sealed class PhpForkServer : IAsyncDisposable
{
    private readonly TestWorker _worker;
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly Lock _lock = new();
    private readonly SortedDictionary<long, TaskCompletionSource<string?>> _waiting = [];
    private long _last;
    private bool _ended;
    private int _stopped;

    private PhpForkServer(TestWorker worker, HashSet<int> settled)
    {
        _worker = worker;
        Settled = settled;
    }

    /// <summary>The mutants that its forks cannot run: it has run their code, or used their values, itself.</summary>
    public IReadOnlySet<int> Settled { get; }

    /// <summary>True once the process is gone; the next request needs a new server.</summary>
    public bool Ended
    {
        get
        {
            lock (_lock)
            {
                return _ended;
            }
        }
    }

    /// <summary>Waits until a started process is ready.</summary>
    public static async Task<PhpForkServer> StartAsync(Func<TestWorker> start, TimeSpan timeout, CancellationToken cancellationToken)
    {
        TestWorker worker = start();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        string? ready = null;
        try
        {
            ready = await worker.ReadAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Said below.
        }
        catch (OperationCanceledException)
        {
            await worker.StopAsync().ConfigureAwait(false);
            throw;
        }

        if (ready is null)
        {
            await worker.StopAsync().ConfigureAwait(false);
            throw new TreeRunFailedException($"The PHPUnit worker did not start: {TreeBuild.Tail(worker.Log)}");
        }

        using JsonDocument said = JsonDocument.Parse(ready);
        var server = new PhpForkServer(worker, said.RootElement.TryGetProperty("fixed", out JsonElement settled) ? [.. settled.EnumerateArray().Select(m => m.GetInt32())] : []);
        _ = server.ReadAsync();
        return server;
    }

    /// <summary>
    /// Runs a request; null when the process ended without an answer. The caller's time limit is for a server that hangs:
    /// the server itself stops a fork that takes too long.
    /// </summary>
    public async Task<string?> AskAsync(JsonObject request, CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        long id;
        lock (_lock)
        {
            if (_ended)
            {
                return null;
            }

            id = ++_last;
            _waiting.Add(id, answer);
        }

        request["id"] = id;
        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await _worker.SendAsync(request.ToJsonString(), cancellationToken).ConfigureAwait(false))
            {
                End();
            }
        }
        finally
        {
            _writing.Release();
        }

        return await answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Kills the process with its forks.</summary>
    public async ValueTask DisposeAsync()
    {
        End();
        if (Interlocked.Exchange(ref _stopped, 1) == 1)
        {
            return;
        }

        await _worker.StopAsync().ConfigureAwait(false);
    }

    private async Task ReadAsync()
    {
        try
        {
            while (await _worker.ReadAsync(CancellationToken.None).ConfigureAwait(false) is { } line)
            {
                using JsonDocument document = JsonDocument.Parse(line);
                TaskCompletionSource<string?>? answered = null;
                lock (_lock)
                {
                    long id = document.RootElement.TryGetProperty("id", out JsonElement given) ? given.GetInt64() : _waiting.Keys.FirstOrDefault();
                    _waiting.Remove(id, out answered);
                }

                answered?.TrySetResult(line);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or JsonException)
        {
            // The process was stopped, or says something else than answers: there will be none.
        }

        End();
    }

    private void End()
    {
        TaskCompletionSource<string?>[] left;
        lock (_lock)
        {
            _ended = true;
            left = [.. _waiting.Values];
            _waiting.Clear();
        }

        foreach (TaskCompletionSource<string?> answer in left)
        {
            answer.TrySetResult(null);
        }
    }
}

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.JavaScript;

/// <summary>Thrown when a test server does not answer within its time limit. The process is killed.</summary>
public sealed class TestServerTimeoutException(TimeSpan timeout) : Exception($"The test runner did not answer within {timeout.TotalMilliseconds:0} ms.");

/// <summary>Thrown when a test server fails to start or exits before answering.</summary>
public sealed class TestServerFailedException(string message) : Exception(message);

/// <summary>
/// One warm <c>mutate-js test</c> process. Requests are JSON lines on standard input; answers are lines on
/// standard output that start with <c>@@mutate </c>, so anything the tests print is skipped. One request at a time.
/// </summary>
internal sealed class TestServerProcess : IAsyncDisposable
{
    private const string Mark = "@@mutate ";
    private readonly Process _process;
    private readonly OutputTail _stderr = new();
    private readonly string _sandbox;
    private int _nextId;
    private int _disposals;

    private TestServerProcess(Process process, string root)
    {
        _process = process;
        // Where the engine's sandbox.mjs puts the instrumented copy; the engine removes it unless it is killed.
        _sandbox = Path.Combine(root, ".mutate", "sandbox", process.Id.ToString(CultureInfo.InvariantCulture));
        _process.ErrorDataReceived += (_, e) => _stderr.Add(e.Data);
        _process.BeginErrorReadLine();
    }

    /// <summary>The number of mutants the process found; it must match the language module's.</summary>
    public int Mutants { get; private set; }

    /// <summary>The test framework the process drives.</summary>
    public string Runner { get; private set; } = null!;

    /// <summary>Starts a process and waits until its test runner is ready.</summary>
    public static async Task<TestServerProcess> StartAsync(NodeEngine engine, string root, IEnumerable<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        Process process = NodeEngine.StartProcess(engine.StartInfo(root, ["test", .. arguments]));
        var server = new TestServerProcess(process, root);
        try
        {
            JsonElement ready = await server.ReadAnswerAsync(0, timeout, cancellationToken).ConfigureAwait(false);
            if (ready.TryGetProperty("error", out JsonElement error))
            {
                throw new TestServerFailedException($"The test runner did not start: {error.GetString()}");
            }

            server.Mutants = ready.GetProperty("mutants").GetInt32();
            server.Runner = ready.GetProperty("runner").GetString()!;
            return server;
        }
        catch
        {
            await server.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Sends a request (its <c>id</c> is added) and returns the answer.</summary>
    public async Task<JsonElement> SendAsync(Action<Utf8JsonWriter> writeFields, TimeSpan timeout, CancellationToken cancellationToken)
    {
        int id = ++_nextId;
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", id);
            writeFields(writer);
            writer.WriteEndObject();
        }

        try
        {
            await _process.StandardInput.WriteLineAsync(Encoding.UTF8.GetString(buffer.ToArray()).AsMemory(), cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The process has ended: reading its answer says how.
        }

        JsonElement answer = await ReadAnswerAsync(id, timeout, cancellationToken).ConfigureAwait(false);
        return answer.TryGetProperty("error", out JsonElement error)
            ? throw new TestServerFailedException($"mutate-js: {error.GetString()}")
            : answer;
    }

    private async Task<JsonElement> ReadAnswerAsync(int id, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            while (await _process.StandardOutput.ReadLineAsync(limit.Token).ConfigureAwait(false) is { } line)
            {
                if (line.StartsWith(Mark, StringComparison.Ordinal)
                    && JsonSerializer.Deserialize<JsonElement>(line[Mark.Length..]) is var answer
                    && answer.GetProperty("id").GetInt32() == id)
                {
                    return answer;
                }
            }

            await _process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            throw new TestServerFailedException($"The test runner exited with code {_process.ExitCode} before answering. {_stderr}".Trim());
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Kill();
            throw new TestServerTimeoutException(timeout);
        }
    }

    /// <summary>Kills the process and everything it started.</summary>
    public void Kill()
    {
        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        // The runner disposes a process that failed at once, and every process at its end.
        if (Interlocked.Increment(ref _disposals) > 1)
        {
            return;
        }

        using Process process = _process;
        try
        {
            await process.StandardInput.WriteLineAsync("{\"id\":-1,\"cmd\":\"exit\"}").ConfigureAwait(false);
        }
        catch (IOException)
        {
            // It has ended.
        }

        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await process.WaitForExitAsync(wait.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // It does not answer.
        }

        // And what it started.
        Kill();
        DeleteSandbox();
    }

    private void DeleteSandbox()
    {
        try
        {
            // Links (node_modules) are removed, not followed.
            Directory.Delete(_sandbox, recursive: true);
            Directory.Delete(Path.GetDirectoryName(_sandbox)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The engine removed it, another process's copy lies next to it, or a file is still in use: the next run removes it.
        }
    }
}

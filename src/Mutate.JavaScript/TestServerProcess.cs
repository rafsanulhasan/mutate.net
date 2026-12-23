using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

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
    private readonly StringBuilder _stderr = new();
    private readonly Lock _stderrLock = new();
    private readonly string _sandbox;
    private int _nextId;

    private TestServerProcess(Process process, string root)
    {
        _process = process;
        // Where the engine's sandbox.mjs puts the instrumented copy; the engine removes it unless it is killed.
        _sandbox = Path.Combine(root, ".mutate", "sandbox", process.Id.ToString(CultureInfo.InvariantCulture));
        _process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null)
            {
                return;
            }

            lock (_stderrLock)
            {
                // Keep the tail: it holds the error that matters.
                if (_stderr.Length > 16_000)
                {
                    _stderr.Remove(0, _stderr.Length - 8_000);
                }

                _stderr.AppendLine(e.Data);
            }
        };
        _process.BeginErrorReadLine();
    }

    /// <summary>The number of mutants the process found; it must match the language module's.</summary>
    public int Mutants { get; private set; }

    /// <summary>The test framework the process drives.</summary>
    public string Runner { get; private set; } = "";

    /// <summary>Starts a process and waits until its test runner is ready.</summary>
    public static async Task<TestServerProcess> StartAsync(NodeEngine engine, string root, IEnumerable<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        Process process = NodeEngine.StartProcess(engine.StartInfo(root, ["test", .. arguments]));
        var server = new TestServerProcess(process, root);
        try
        {
            using JsonDocument ready = await server.ReadAnswerAsync(0, timeout, cancellationToken).ConfigureAwait(false);
            if (ready.RootElement.TryGetProperty("error", out JsonElement error))
            {
                throw new TestServerFailedException($"The test runner did not start: {error.GetString()}");
            }

            server.Mutants = ready.RootElement.GetProperty("mutants").GetInt32();
            server.Runner = ready.RootElement.TryGetProperty("runner", out JsonElement runner) ? runner.GetString() ?? "" : "";
            return server;
        }
        catch
        {
            await server.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Sends a request (its <c>id</c> is added) and returns the answer.</summary>
    public async Task<JsonDocument> SendAsync(Action<Utf8JsonWriter> writeFields, TimeSpan timeout, CancellationToken cancellationToken)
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

        await _process.StandardInput.WriteLineAsync(Encoding.UTF8.GetString(buffer.ToArray()).AsMemory(), cancellationToken).ConfigureAwait(false);
        await _process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
        JsonDocument answer = await ReadAnswerAsync(id, timeout, cancellationToken).ConfigureAwait(false);
        if (answer.RootElement.TryGetProperty("error", out JsonElement error))
        {
            string message = error.GetString() ?? "unknown error";
            answer.Dispose();
            throw new TestServerFailedException($"mutate-js: {message}");
        }

        return answer;
    }

    private async Task<JsonDocument> ReadAnswerAsync(int id, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            while (true)
            {
                string? line = await _process.StandardOutput.ReadLineAsync(limit.Token).ConfigureAwait(false);
                if (line is null)
                {
                    await _process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                    throw new TestServerFailedException($"The test runner exited with code {_process.ExitCode} before answering. {ErrorOutput()}".Trim());
                }

                if (!line.StartsWith(Mark, StringComparison.Ordinal))
                {
                    continue;
                }

                JsonDocument answer = JsonDocument.Parse(line.AsMemory(Mark.Length));
                if (answer.RootElement.TryGetProperty("id", out JsonElement answerId) && answerId.GetInt32() == id)
                {
                    return answer;
                }

                answer.Dispose();
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Kill();
            throw new TestServerTimeoutException(timeout);
        }
    }

    /// <summary>The last lines the process wrote to standard error.</summary>
    public string ErrorOutput()
    {
        lock (_stderrLock)
        {
            return _stderr.ToString().Trim();
        }
    }

    /// <summary>Kills the process and everything it started.</summary>
    public void Kill()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                await _process.StandardInput.WriteLineAsync("{\"id\":-1,\"cmd\":\"exit\"}").ConfigureAwait(false);
                await _process.StandardInput.FlushAsync().ConfigureAwait(false);
                using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await _process.WaitForExitAsync(wait.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException)
        {
            // Not answering: kill it below.
        }

        Kill();
        _process.Dispose();
        DeleteSandbox();
    }

    private void DeleteSandbox()
    {
        try
        {
            if (Directory.Exists(_sandbox))
            {
                // Links (node_modules) are removed, not followed.
                Directory.Delete(_sandbox, recursive: true);
                Directory.Delete(Path.GetDirectoryName(_sandbox)!);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another process's copy lies next to it, or a file is still in use: the next run removes it.
        }
    }
}

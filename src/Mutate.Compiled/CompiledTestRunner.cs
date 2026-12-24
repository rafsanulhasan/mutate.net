using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.Compiled;

/// <summary>Settings for <see cref="CompiledTestRunner"/>.</summary>
public sealed class CompiledTestRunnerOptions
{
    /// <summary>The engine.</summary>
    public required CompiledEngine Engine { get; init; }

    /// <summary>The modules as the user built them.</summary>
    public required IReadOnlyList<string> Modules { get; init; }

    /// <summary>What the engine wrote for each of <see cref="Modules"/>, in the same order.</summary>
    public required IReadOnlyList<string> MutatedModules { get; init; }

    /// <summary>The project folder: the tests can read its files, as their current folder.</summary>
    public required string ProjectDirectory { get; init; }

    /// <summary>How many tests may run at once.</summary>
    public required int Concurrency { get; init; }

    /// <summary>The limit for each test in the coverage pass.</summary>
    public TimeSpan CoverageTimeout { get; init; } = TimeSpan.FromMinutes(10);
}

/// <summary>
/// Runs the tests of compiled code. One engine process holds the modules or programs and gives every test an instance or
/// a process of its own.
/// </summary>
public sealed class CompiledTestRunner : ITestRunner
{
    private static readonly TimeSpan s_shortTurn = TimeSpan.FromMilliseconds(500);
    private readonly CompiledTestRunnerOptions _options;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _waiting = new();
    private readonly SemaphoreSlim _writing = new(1);
    private readonly StringBuilder _errors = new();
    private readonly Dictionary<string, (int Module, string Name)> _tests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TimeSpan> _durations = new(StringComparer.Ordinal);
    private Process? _process;
    private Task _reading = Task.CompletedTask;
    private volatile bool _ended;
    private int _lastRequest;

    /// <summary>Creates a runner.</summary>
    public CompiledTestRunner(CompiledTestRunnerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        Start();
        var running = new List<Task<(TestCoverage Coverage, string Output)>>();
        for (int m = 0; m < _options.Modules.Count; m++)
        {
            int module = m;
            string file = _options.Modules[m];
            string name = CompiledFiles.DisplayName(file);
            // Any change to the module may change what a test does, so it makes every kept verdict of its tests stale.
            string fingerprint = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false)));
            JsonElement list = await AskAsync(json =>
            {
                json.WriteString("op", "list");
                json.WriteNumber("module", module);
            }, Path.GetFileName(file), cancellationToken).ConfigureAwait(false);
            foreach (string test in list.GetProperty("tests").EnumerateArray().Select(t => t.GetString()!))
            {
                string id = string.Create(CultureInfo.InvariantCulture, $"{module}:{test}");
                _tests[id] = (module, test);
                running.Add(CoverAsync(id, $"{name} > {test}", fingerprint, cancellationToken));
            }
        }

        (TestCoverage Coverage, string Output)[] results = await Task.WhenAll(running).ConfigureAwait(false);
        (TestCoverage Coverage, string Output)[] failed = [.. results.Where(r => !r.Coverage.Passed)];
        if (failed.Length > 0)
        {
            // The runtime is not the user's own, so what the test printed there has to be shown.
            string names = string.Join(Environment.NewLine, failed.Take(10).Select(f => "  " + f.Coverage.DisplayName));
            throw new CompiledRunFailedException($"{failed.Length} of {results.Length} tests fail without a mutant:{Environment.NewLine}{names}{Environment.NewLine}Output of {failed[0].Coverage.DisplayName}:{Environment.NewLine}{failed[0].Output.Trim()}");
        }

        foreach ((TestCoverage coverage, _) in results)
        {
            _durations[coverage.TestId] = coverage.Duration;
        }

        return new CoverageResult([.. results.Select(r => r.Coverage)], []);
    }

    private async Task<(TestCoverage Coverage, string Output)> CoverAsync(string id, string displayName, string fingerprint, CancellationToken cancellationToken)
    {
        JsonElement answer = await RunAsync(id, json => json.WriteBoolean("coverage", true), _options.CoverageTimeout, cancellationToken).ConfigureAwait(false);
        string outcome = answer.GetProperty("outcome").GetString()!;
        (int Id, long Count)[] hits = [.. answer.GetProperty("hits").EnumerateArray().Select(h => (h[0].GetInt32(), h[1].GetInt64()))];
        var coverage = new TestCoverage(
            id,
            displayName,
            outcome == "passed",
            Elapsed(answer),
            [.. hits.Select(h => h.Id)],
            fingerprint,
            HitCounts: [.. hits.Select(h => (int)Math.Min(h.Count, int.MaxValue))]);
        string output = outcome == "timeout"
            ? string.Create(CultureInfo.InvariantCulture, $"It did not finish within {_options.CoverageTimeout.TotalMinutes} minutes.")
            : answer.GetProperty("output").GetString()!;
        return (coverage, output);
    }

    /// <inheritdoc />
    /// <remarks>Every test runs in a fresh instance, so <paramref name="freshHost"/> changes nothing.</remarks>
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        TimeSpan total = TimeSpan.Zero;
        bool hitLimitReached = false;
        var endless = new List<string>();

        // A mutant can make one test loop and another fail, and which one comes first is chance: these tests take well
        // under a millisecond. So every test gets a turn, a short one, before one that does not end decides.
        foreach (string id in testIds)
        {
            TimeSpan turn = _durations[id] * 2 + s_shortTurn;
            switch (await OutcomeAsync(id, turn).ConfigureAwait(false))
            {
                case "failed":
                    return new MutantRunResult(MutantStatus.Killed, id, total);
                case "hitLimit":
                    hitLimitReached = true;
                    break;
                case "timeout":
                    endless.Add(id);
                    break;
            }
        }

        if (hitLimitReached)
        {
            return new MutantRunResult(MutantStatus.HitLimit, null, total, MutantRunResult.HitLimitReason(hitLimit));
        }

        foreach (string id in endless)
        {
            switch (await OutcomeAsync(id, timeout).ConfigureAwait(false))
            {
                case "failed":
                    return new MutantRunResult(MutantStatus.Killed, id, total);
                case "hitLimit":
                    return new MutantRunResult(MutantStatus.HitLimit, null, total, MutantRunResult.HitLimitReason(hitLimit));
                case "timeout":
                    return new MutantRunResult(MutantStatus.Timeout, null, total);
            }
        }

        return new MutantRunResult(MutantStatus.Survived, null, total);

        async Task<string> OutcomeAsync(string id, TimeSpan limit)
        {
            TimeSpan left = timeout - total;
            if (left <= TimeSpan.Zero)
            {
                return "timeout";
            }

            JsonElement answer = await RunAsync(id, json =>
            {
                json.WriteNumber("mutant", mutantId);
                json.WriteNumber("hitLimit", hitLimit);
            }, limit < left ? limit : left, cancellationToken).ConfigureAwait(false);
            total += Elapsed(answer);
            return answer.GetProperty("outcome").GetString()!;
        }
    }

    private static TimeSpan Elapsed(JsonElement answer) => TimeSpan.FromMilliseconds(answer.GetProperty("ms").GetDouble());

    private Task<JsonElement> RunAsync(string testId, Action<Utf8JsonWriter> write, TimeSpan timeout, CancellationToken cancellationToken)
    {
        (int module, string name) = _tests[testId];
        return AskAsync(json =>
        {
            json.WriteString("op", "run");
            json.WriteNumber("module", module);
            json.WriteString("test", name);
            json.WriteNumber("timeoutMs", (long)timeout.TotalMilliseconds);
            write(json);
        }, testId, cancellationToken);
    }

    private void Start()
    {
        var start = new ProcessStartInfo(_options.Engine.CorePath)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in (string[])["serve", "--root", _options.ProjectDirectory, .. _options.MutatedModules.SelectMany(m => new[] { "--module", m }), "--threads", _options.Concurrency.ToString(CultureInfo.InvariantCulture)])
        {
            start.ArgumentList.Add(argument);
        }

        _process = Process.Start(start)!;
        _process.ErrorDataReceived += (_, e) =>
        {
            lock (_errors)
            {
                _errors.AppendLine(e.Data);
            }
        };
        _process.BeginErrorReadLine();
        _reading = ReadAsync(_process);
    }

    private async Task ReadAsync(Process process)
    {
        while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            using JsonDocument answer = JsonDocument.Parse(line);
            if (_waiting.TryRemove(answer.RootElement.GetProperty("id").GetInt32(), out TaskCompletionSource<JsonElement>? waiting))
            {
                waiting.SetResult(answer.RootElement.Clone());
            }
        }

        await process.WaitForExitAsync().ConfigureAwait(false);
        _ended = true;
        foreach (int id in _waiting.Keys)
        {
            if (_waiting.TryRemove(id, out TaskCompletionSource<JsonElement>? waiting))
            {
                waiting.SetException(Ended());
            }
        }
    }

    private CompiledRunFailedException Ended()
    {
        lock (_errors)
        {
            return new CompiledRunFailedException($"{_options.Engine.Kind.EngineName} stopped: {_errors.ToString().Trim()}");
        }
    }

    /// <summary>Sends a request and waits for its answer; <paramref name="subject"/> names it in an error.</summary>
    private async Task<JsonElement> AskAsync(Action<Utf8JsonWriter> write, string subject, CancellationToken cancellationToken)
    {
        int id = Interlocked.Increment(ref _lastRequest);
        using var request = new MemoryStream();
        using (var json = new Utf8JsonWriter(request))
        {
            json.WriteStartObject();
            json.WriteNumber("id", id);
            write(json);
            json.WriteEndObject();
        }

        var waiting = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = waiting;
        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _process!.StandardInput.WriteLineAsync(Encoding.UTF8.GetString(request.ToArray())).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The engine is gone: the reader says why.
        }
        finally
        {
            _writing.Release();
        }

        if (_ended && _waiting.TryRemove(id, out _))
        {
            throw Ended();
        }

        JsonElement answer = await waiting.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        return answer.TryGetProperty("error", out JsonElement error)
            ? throw new CompiledRunFailedException($"{subject}: {error.GetString()}")
            : answer;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_process is { } process)
        {
            _process = null;
            try
            {
                process.Kill(); // it holds nothing worth an orderly end, and a test may still run
            }
            catch (InvalidOperationException)
            {
                // It has ended already.
            }

            await _reading.ConfigureAwait(false);
            process.Dispose();
        }

        _writing.Dispose();
    }
}

/// <summary>The tests could not be listed or run, or fail with no mutant active.</summary>
public sealed class CompiledRunFailedException(string message) : Exception(message);

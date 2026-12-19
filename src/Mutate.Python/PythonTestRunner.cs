using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MutateNet.Core;

namespace MutateNet.Python;

/// <summary>Settings for <see cref="PythonTestRunner"/>.</summary>
public sealed class PythonTestRunnerOptions
{
    /// <summary>The engine (for Python).</summary>
    public required PythonEngine Engine { get; init; }

    /// <summary>The instrumented copy of the project; the tests run there.</summary>
    public required string SandboxDirectory { get; init; }

    /// <summary>The folder with the runtime and the pytest plugin.</summary>
    public required string RuntimeDirectory { get; init; }

    /// <summary>Where the coverage pass writes the mutants each test reaches.</summary>
    public required string CoverageFile { get; init; }

    /// <summary>The most worker processes at once (match the scheduler's concurrency).</summary>
    public int Concurrency { get; init; } = Math.Max(1, Environment.ProcessorCount / 2);

    /// <summary>The limit for the coverage pass and for a worker to collect the tests.</summary>
    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromMinutes(10);
}

/// <summary>
/// Runs a Python project's tests with pytest against mutants. The coverage pass runs the whole suite once and
/// records, through mutate.net's pytest plugin, the mutants each test reaches. Mutants then run in worker
/// processes that collect the tests once and run the covering tests of one mutant after another, switching
/// <c>__mutate__</c> in between. A mutant that runs on import (module or class level) runs in a fresh pytest
/// process instead, and a worker that runs past the time limit is stopped and replaced.
/// </summary>
public sealed partial class PythonTestRunner : ITestRunner
{
    private const string Mark = "@@mutate ";
    private readonly PythonTestRunnerOptions _options;
    private readonly ConcurrentBag<Worker> _idle = [];
    private readonly ConcurrentBag<Worker> _all = [];
    private readonly HashSet<int> _static = [];
    private int _testCount;
    private int _processes;

    /// <summary>Creates a runner.</summary>
    public PythonTestRunner(PythonTestRunnerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <summary>Test processes started so far.</summary>
    public int ProcessesStarted => _processes;

    private Dictionary<string, string?> Environment() =>
        PythonLanguageModule.Environment(_options.SandboxDirectory, _options.RuntimeDirectory);

    private static IEnumerable<string> Pytest(params IEnumerable<string> extra) =>
        ["-m", "pytest", "-p", "__mutate_plugin__", "-p", "no:cacheprovider", "-q", "--no-header", .. extra];

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        if (File.Exists(_options.CoverageFile))
        {
            File.Delete(_options.CoverageFile);
        }

        Dictionary<string, string?> environment = Environment();
        environment["MUTATE_COVERAGE"] = _options.CoverageFile;
        Interlocked.Increment(ref _processes);
        ProcessResult run = await ProcessRunner.RunAsync(_options.Engine.PythonPath, Pytest(), _options.SandboxDirectory, environment, _options.StartTimeout, cancellationToken).ConfigureAwait(false);
        if (!File.Exists(_options.CoverageFile) || run.ExitCode is not (0 or 1))
        {
            throw new PythonRunFailedException($"pytest could not run the tests (exit code {run.ExitCode}): {Tail(run.Output + run.Error)}");
        }

        using JsonDocument document = JsonDocument.Parse(await File.ReadAllTextAsync(_options.CoverageFile, cancellationToken).ConfigureAwait(false));
        var tests = new List<TestCoverage>();
        foreach (JsonElement test in document.RootElement.GetProperty("tests").EnumerateArray())
        {
            string id = test.GetProperty("id").GetString()!;
            tests.Add(new TestCoverage(
                id,
                id,
                test.GetProperty("passed").GetBoolean(),
                TimeSpan.FromSeconds(test.GetProperty("duration").GetDouble()),
                [.. test.GetProperty("hits").EnumerateArray().Select(h => h.GetInt32())]));
        }

        int[] statics = [.. document.RootElement.GetProperty("static").EnumerateArray().Select(h => h.GetInt32())];
        _static.UnionWith(statics);
        _testCount = tests.Count;
        return new CoverageResult(tests, statics);
    }

    /// <inheritdoc />
    public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        if (testIds.Count == 0)
        {
            return new MutantRunResult(MutantStatus.Survived, null, TimeSpan.Zero);
        }

        if (freshHost || _static.Contains(mutantId))
        {
            return await RunFreshAsync(mutantId, testIds, timeout, cancellationToken).ConfigureAwait(false);
        }

        Worker worker = _idle.TryTake(out Worker? idle) ? idle : await StartWorkerAsync(cancellationToken).ConfigureAwait(false);
        long start = Stopwatch.GetTimestamp();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            string request = JsonSerializer.Serialize(new { mutant = mutantId, tests = testIds });
            await worker.Process.StandardInput.WriteLineAsync(request.AsMemory(), limit.Token).ConfigureAwait(false);
            await worker.Process.StandardInput.FlushAsync(limit.Token).ConfigureAwait(false);
            JsonElement? reply = await worker.ReadAsync(limit.Token).ConfigureAwait(false);
            TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
            if (reply is not { } message)
            {
                // The worker died: the mutant crashed or exited the interpreter.
                worker.Stop();
                return new MutantRunResult(MutantStatus.Killed, null, elapsed);
            }

            _idle.Add(worker);
            return message.GetProperty("killed").GetBoolean()
                ? new MutantRunResult(MutantStatus.Killed, message.GetProperty("test").GetString(), elapsed)
                : new MutantRunResult(MutantStatus.Survived, null, elapsed);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            worker.Stop();
            return new MutantRunResult(MutantStatus.Timeout, null, timeout);
        }
        catch (IOException)
        {
            worker.Stop();
            return new MutantRunResult(MutantStatus.Killed, null, Stopwatch.GetElapsedTime(start));
        }
    }

    /// <summary>Runs a mutant's tests in a pytest process of its own, with the mutant active from the start.</summary>
    private async Task<MutantRunResult> RunFreshAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, CancellationToken cancellationToken)
    {
        Dictionary<string, string?> environment = Environment();
        environment["MUTATE_ACTIVE"] = mutantId.ToString(CultureInfo.InvariantCulture);
        // Every test, or the long list of node ids would not fit a command line.
        IEnumerable<string> selection = testIds.Count >= _testCount || testIds.Sum(t => t.Length + 3) > 16_000 ? [] : testIds;
        Interlocked.Increment(ref _processes);
        ProcessResult run = await ProcessRunner.RunAsync(_options.Engine.PythonPath, Pytest(["-x", "-rfE", .. selection]), _options.SandboxDirectory, environment, timeout, cancellationToken).ConfigureAwait(false);
        if (run.TimedOut)
        {
            return new MutantRunResult(MutantStatus.Timeout, null, timeout);
        }

        if (run.ExitCode is 0 or 5)
        {
            return new MutantRunResult(MutantStatus.Survived, null, run.Elapsed);
        }

        Match failed = FailLine().Match(run.Output);
        return new MutantRunResult(MutantStatus.Killed, failed.Success ? failed.Groups["id"].Value : null, run.Elapsed);
    }

    private async Task<Worker> StartWorkerAsync(CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(_options.Engine.PythonPath)
        {
            WorkingDirectory = _options.SandboxDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (string argument in Pytest())
        {
            info.ArgumentList.Add(argument);
        }

        foreach ((string name, string? value) in Environment())
        {
            if (value is null)
            {
                info.Environment.Remove(name);
            }
            else
            {
                info.Environment[name] = value;
            }
        }

        info.Environment["MUTATE_WORKER"] = "1";
        Interlocked.Increment(ref _processes);
        var worker = new Worker(Process.Start(info) ?? throw new PythonRunFailedException("Could not start Python."));
        _all.Add(worker);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_options.StartTimeout);
        JsonElement? ready;
        try
        {
            ready = await worker.ReadAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            ready = null;
        }

        if (ready is null || !ready.Value.TryGetProperty("ready", out _))
        {
            worker.Stop();
            throw new PythonRunFailedException($"A pytest worker did not start: {Tail(worker.Log)}");
        }

        return worker;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        foreach (Worker worker in _all)
        {
            worker.Stop();
        }

        return ValueTask.CompletedTask;
    }

    private static string Tail(string text)
    {
        string trimmed = text.Trim();
        return trimmed.Length <= 3000 ? trimmed : "..." + trimmed[^3000..];
    }

    [GeneratedRegex(@"^(?:FAILED|ERROR) (?<id>\S+)", RegexOptions.Multiline)]
    private static partial Regex FailLine();

    /// <summary>A pytest process that collected the tests once and runs mutants on request.</summary>
    private sealed class Worker
    {
        private readonly StringBuilder _log = new();

        public Worker(Process process)
        {
            Process = process;
            Process.ErrorDataReceived += (_, e) =>
            {
                lock (_log)
                {
                    if (e.Data is not null && _log.Length < 100_000)
                    {
                        _log.AppendLine(e.Data);
                    }
                }
            };
            Process.BeginErrorReadLine();
        }

        public Process Process { get; }

        public string Log
        {
            get
            {
                lock (_log)
                {
                    return _log.ToString();
                }
            }
        }

        /// <summary>The next message from the plugin, or null when the process ended.</summary>
        public async Task<JsonElement?> ReadAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                string? line = await Process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    return null;
                }

                if (line.StartsWith(Mark, StringComparison.Ordinal))
                {
                    using JsonDocument document = JsonDocument.Parse(line[Mark.Length..]);
                    return document.RootElement.Clone();
                }

                lock (_log)
                {
                    if (_log.Length < 100_000)
                    {
                        _log.AppendLine(line);
                    }
                }
            }
        }

        public void Stop()
        {
            try
            {
                if (!Process.HasExited)
                {
                    Process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }
        }
    }
}

/// <summary>The tests could not be run at all, with no mutant active.</summary>
public sealed class PythonRunFailedException(string message) : Exception(message);

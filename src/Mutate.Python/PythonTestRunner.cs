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

    /// <summary>How the coverage pass finds the mutants each test reaches.</summary>
    public PythonCoverageMode CoverageMode { get; init; } = PythonCoverageMode.Switch;

    /// <summary>The scheduler's timeout factor; scales the switches' measured overhead into time limits.</summary>
    public double TimeoutFactor { get; init; } = 1.5;

    /// <summary>For <see cref="PythonCoverageMode.Monitoring"/>: the project's own folder, copied plain for the pass.</summary>
    public string? ProjectRoot { get; init; }

    /// <summary>For <see cref="PythonCoverageMode.Monitoring"/>: the lines each mutant spans (see <see cref="PythonLanguageModule.MutantMapFile"/>).</summary>
    public string? MutantMapFile { get; init; }
}

/// <summary>How the Python coverage pass finds the mutants each test reaches.</summary>
public enum PythonCoverageMode
{
    /// <summary>
    /// Run the instrumented copy and record every <c>__mutate__(id)</c> switch a test evaluates. Exact to the
    /// expression, and the per-test times include the switches' cost; slow on code with hot loops.
    /// </summary>
    Switch,

    /// <summary>
    /// Run a plain copy of the project under <c>sys.monitoring</c> (Python 3.12+), one LINE event per line and test.
    /// Close to the speed of a plain test run; a mutant counts as reached when any line of its statement ran, so a
    /// test can be listed for a mutant on that statement it never reached (more tests run, none is missed). Workers
    /// then time every test on the instrumented code once, and time limits allow for the switches' cost. Falls back
    /// to <see cref="Switch"/> on older Python.
    /// </summary>
    Monitoring,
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

    /// <summary>The exit code of a fresh pytest process that the switch ended at the hit limit.</summary>
    private const int HitLimitExitCode = 86;
    private readonly PythonTestRunnerOptions _options;
    private readonly ConcurrentBag<Worker> _idle = [];
    private readonly ConcurrentBag<Worker> _all = [];
    private readonly HashSet<int> _static = [];

    // Tests whose switch hits are counted (by the coverage pass, or by calibration in monitoring mode), and whether
    // hits outside tests (on import) are: a mutant run is held to its hit limit only when every count it rests on is.
    private readonly HashSet<string> _counted = new(StringComparer.Ordinal);
    private bool _staticCounted;
    private readonly Dictionary<string, Dictionary<int, int>> _calibratedCounts = new(StringComparer.Ordinal);
    private Dictionary<int, int>? _importCounts;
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

    /// <summary>How much slower the instrumented code ran than the plain code in calibration (1 when not measured).</summary>
    public double SwitchOverhead { get; private set; } = 1.0;

    private readonly Dictionary<string, TimeSpan> _plain = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TimeSpan> _instrumented = new(StringComparer.Ordinal);

    /// <summary>The coverage mode the pass ran with (Monitoring falls back to Switch before Python 3.12).</summary>
    public PythonCoverageMode CoverageModeUsed { get; private set; } = PythonCoverageMode.Switch;

    private async Task<bool> SupportsMonitoringAsync(CancellationToken cancellationToken)
    {
        ProcessResult result = await ProcessRunner.RunAsync(
            _options.Engine.PythonPath, ["-c", "import sys; sys.exit(0 if hasattr(sys, 'monitoring') else 3)"], _options.SandboxDirectory, null, TimeSpan.FromMinutes(1), cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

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
        string directory = _options.SandboxDirectory;
        if (_options.CoverageMode == PythonCoverageMode.Monitoring && await SupportsMonitoringAsync(cancellationToken).ConfigureAwait(false))
        {
            string plain = Path.Combine(Path.GetDirectoryName(_options.SandboxDirectory)!, "plain");
            if (Directory.Exists(plain))
            {
                Directory.Delete(plain, recursive: true);
            }

            PythonLanguageModule.Copy(
                _options.ProjectRoot ?? throw new InvalidOperationException("ProjectRoot is required for monitoring coverage."),
                plain,
                Path.GetDirectoryName(Path.GetDirectoryName(_options.SandboxDirectory)!)!);
            environment = PythonLanguageModule.Environment(plain, _options.RuntimeDirectory);
            environment["MUTATE_COVERAGE_MODE"] = "monitoring";
            environment["MUTATE_MAP"] = _options.MutantMapFile ?? throw new InvalidOperationException("MutantMapFile is required for monitoring coverage.");
            environment["MUTATE_ROOT"] = plain;
            directory = plain;
            CoverageModeUsed = PythonCoverageMode.Monitoring;
        }

        environment["MUTATE_COVERAGE"] = _options.CoverageFile;
        Interlocked.Increment(ref _processes);
        ProcessResult run = await ProcessRunner.RunAsync(_options.Engine.PythonPath, Pytest(), directory, environment, _options.StartTimeout, cancellationToken).ConfigureAwait(false);
        if (!File.Exists(_options.CoverageFile) || run.ExitCode is not (0 or 1))
        {
            throw new PythonRunFailedException($"pytest could not run the tests (exit code {run.ExitCode}): {Tail(run.Output + run.Error)}");
        }

        using JsonDocument document = JsonDocument.Parse(await File.ReadAllTextAsync(_options.CoverageFile, cancellationToken).ConfigureAwait(false));
        var tests = new List<TestCoverage>();
        var fingerprints = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (JsonElement test in document.RootElement.GetProperty("tests").EnumerateArray())
        {
            string id = test.GetProperty("id").GetString()!;
            string file = TestFile(id);
            if (!fingerprints.TryGetValue(file, out string? fingerprint))
            {
                fingerprints[file] = fingerprint = Fingerprint(Path.Combine(directory, file));
            }

            int[]? counts = Ints(test, "counts");
            if (counts is not null)
            {
                _counted.Add(id);
            }

            tests.Add(new TestCoverage(
                id,
                id,
                test.GetProperty("passed").GetBoolean(),
                TimeSpan.FromSeconds(test.GetProperty("duration").GetDouble()),
                [.. test.GetProperty("hits").EnumerateArray().Select(h => h.GetInt32())],
                fingerprint,
                HitCounts: counts));
        }

        int[] statics = [.. document.RootElement.GetProperty("static").EnumerateArray().Select(h => h.GetInt32())];
        int[]? staticCounts = Ints(document.RootElement, "staticCounts");
        _staticCounted = staticCounts is not null;
        _static.UnionWith(statics);
        _testCount = tests.Count;
        if (CoverageModeUsed == PythonCoverageMode.Monitoring)
        {
            foreach (TestCoverage test in tests)
            {
                _plain[test.TestId] = test.Duration;
            }

            await CalibrateAsync(tests, cancellationToken).ConfigureAwait(false);

            // Lines are not counted; the calibration run counted each test's switches on the instrumented code, as a
            // mutant run evaluates them. Mutants the lines list but no switch reached count 0 (the floor applies).
            for (int i = 0; i < tests.Count; i++)
            {
                if (_calibratedCounts.TryGetValue(tests[i].TestId, out Dictionary<int, int>? counted))
                {
                    tests[i] = tests[i] with { HitCounts = [.. tests[i].CoveredMutantIds.Select(m => counted.GetValueOrDefault(m))] };
                    _counted.Add(tests[i].TestId);
                }
            }

            if (_importCounts is { } onImport)
            {
                staticCounts = [.. statics.Select(m => onImport.GetValueOrDefault(m))];
                _staticCounted = true;
            }
        }

        return new CoverageResult(tests, statics, staticCounts);
    }

    /// <summary>An array of ints, or null when the plugin did not write it.</summary>
    private static int[]? Ints(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement array) && array.ValueKind == JsonValueKind.Array
            ? [.. array.EnumerateArray().Select(h => h.GetInt32())]
            : null;

    /// <summary>
    /// The plain pass times tests without the <c>__mutate__</c> switches, which slow hot loops down, and by very
    /// different amounts from test to test. Workers (as many as run mutants, so they stay warm for them) run every
    /// passing test once on the instrumented copy, every function on its instrumented copy and no mutant active, and
    /// report each test's time (an upper bound: a mutant only switches its own function to the copy); a mutant's time
    /// limit then grows by what the switches add to its tests, so mutants are not stopped as timeouts for that cost.
    /// The first worker also counts the switches reached while it loads, for the hit limit of import-time mutants.
    /// </summary>
    private async Task CalibrateAsync(List<TestCoverage> tests, CancellationToken cancellationToken)
    {
        // Slowest first, dealt out in turn, so the workers finish at about the same time.
        List<TestCoverage> passing = [.. tests.Where(t => t.Passed).OrderByDescending(t => t.Duration)];
        if (passing.Count == 0)
        {
            return;
        }

        int workers = Math.Clamp(_options.Concurrency, 1, passing.Count);
        List<string>[] chunks = [.. Enumerable.Range(0, workers).Select(_ => new List<string>())];
        for (int i = 0; i < passing.Count; i++)
        {
            chunks[i % workers].Add(passing[i].TestId);
        }

        double plainTotal = passing.Sum(t => t.Duration.TotalSeconds);
        await Task.WhenAll(chunks.Select((chunk, i) => TimeAsync(chunk, countImport: i == 0))).ConfigureAwait(false);
        double measuredPlain = passing.Where(t => _instrumented.ContainsKey(t.TestId)).Sum(t => t.Duration.TotalSeconds);
        double measuredInstrumented = _instrumented.Values.Sum(d => d.TotalSeconds);
        SwitchOverhead = measuredPlain > 0 ? Math.Max(1.0, measuredInstrumented / measuredPlain) : 1.0;

        async Task TimeAsync(List<string> chunk, bool countImport)
        {
            Worker worker = await StartWorkerAsync(cancellationToken, countImport).ConfigureAwait(false);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(Math.Max(120, plainTotal * 20)));
            try
            {
                string request = JsonSerializer.Serialize(new { mutant = -1, tests = chunk, times = true, counts = true });
                await worker.Process.StandardInput.WriteLineAsync(request.AsMemory(), limit.Token).ConfigureAwait(false);
                await worker.Process.StandardInput.FlushAsync(limit.Token).ConfigureAwait(false);
                if (await worker.ReadAsync(limit.Token).ConfigureAwait(false) is not { } reply)
                {
                    worker.Stop();
                    return;
                }

                if (reply.TryGetProperty("counts", out JsonElement counts))
                {
                    lock (_calibratedCounts)
                    {
                        foreach (JsonProperty test in counts.EnumerateObject())
                        {
                            _calibratedCounts[test.Name] = Counts(test.Value);
                        }
                    }
                }

                if (reply.TryGetProperty("times", out JsonElement times))
                {
                    lock (_instrumented)
                    {
                        foreach (JsonProperty time in times.EnumerateObject())
                        {
                            _instrumented[time.Name] = TimeSpan.FromSeconds(time.Value.GetDouble());
                        }
                    }
                }

                _idle.Add(worker);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                worker.Stop();
            }
        }
    }

    /// <summary>The plugin's <c>{"mutant id": times reached}</c>.</summary>
    private static Dictionary<int, int> Counts(JsonElement counts) =>
        counts.EnumerateObject().ToDictionary(
            c => int.Parse(c.Name, NumberStyles.Integer, CultureInfo.InvariantCulture),
            c => c.Value.TryGetInt32(out int count) ? count : int.MaxValue);

    /// <summary>A limit for instrumented runs: the scheduler's limit plus what the switches add to these tests.</summary>
    private TimeSpan Scale(TimeSpan timeout, IReadOnlyList<string> testIds)
    {
        if (_plain.Count == 0 || (_instrumented.Count == 0 && SwitchOverhead <= 1.0))
        {
            return timeout;
        }

        IEnumerable<string> ids = testIds.Count >= _testCount ? _plain.Keys : testIds;
        double extra = 0;
        foreach (string id in ids)
        {
            double plain = _plain.TryGetValue(id, out TimeSpan p) ? p.TotalSeconds : 0;
            double instrumented = _instrumented.TryGetValue(id, out TimeSpan i) ? i.TotalSeconds : plain * SwitchOverhead;
            extra += Math.Max(0, instrumented - plain);
        }

        return timeout + TimeSpan.FromSeconds(extra * _options.TimeoutFactor);
    }

    /// <inheritdoc />
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// Past <paramref name="hitLimit"/> the switch raises in a worker, which stays warm, or ends a fresh process
    /// with exit code 86. The limit is dropped when a count it rests on is unknown: a test the coverage pass or the
    /// calibration did not count (one that failed or hung without a mutant).
    /// </remarks>
    public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        if (testIds.Count == 0)
        {
            return new MutantRunResult(MutantStatus.Survived, null, TimeSpan.Zero);
        }

        if (hitLimit > 0 && (!testIds.All(_counted.Contains) || (!_staticCounted && _static.Contains(mutantId))))
        {
            hitLimit = 0;
        }

        timeout = Scale(timeout, testIds);
        if (freshHost || _static.Contains(mutantId))
        {
            return await RunFreshAsync(mutantId, testIds, timeout, hitLimit, cancellationToken).ConfigureAwait(false);
        }

        Worker worker = _idle.TryTake(out Worker? idle) ? idle : await StartWorkerAsync(cancellationToken).ConfigureAwait(false);
        long start = Stopwatch.GetTimestamp();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            string request = JsonSerializer.Serialize(new { mutant = mutantId, tests = testIds, hitLimit });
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
            if (message.TryGetProperty("hitLimit", out JsonElement limited) && limited.ValueKind == JsonValueKind.True)
            {
                return new MutantRunResult(MutantStatus.HitLimit, null, elapsed, MutantRunResult.HitLimitReason(hitLimit));
            }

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
    private async Task<MutantRunResult> RunFreshAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, int hitLimit, CancellationToken cancellationToken)
    {
        Dictionary<string, string?> environment = Environment();
        environment["MUTATE_ACTIVE"] = mutantId.ToString(CultureInfo.InvariantCulture);
        if (hitLimit > 0)
        {
            environment["MUTATE_HIT_LIMIT"] = hitLimit.ToString(CultureInfo.InvariantCulture);
        }

        // Every test, or the long list of node ids would not fit a command line.
        IEnumerable<string> selection = testIds.Count >= _testCount || testIds.Sum(t => t.Length + 3) > 16_000 ? [] : testIds;
        Interlocked.Increment(ref _processes);
        ProcessResult run = await ProcessRunner.RunAsync(_options.Engine.PythonPath, Pytest(["-x", "-rfE", .. selection]), _options.SandboxDirectory, environment, timeout, cancellationToken).ConfigureAwait(false);
        if (run.TimedOut)
        {
            return new MutantRunResult(MutantStatus.Timeout, null, timeout);
        }

        if (hitLimit > 0 && run.ExitCode == HitLimitExitCode && run.Error.Contains("mutate.net: hit limit reached", StringComparison.Ordinal))
        {
            return new MutantRunResult(MutantStatus.HitLimit, null, run.Elapsed, MutantRunResult.HitLimitReason(hitLimit));
        }

        if (run.ExitCode is 0 or 5)
        {
            return new MutantRunResult(MutantStatus.Survived, null, run.Elapsed);
        }

        Match failed = FailLine().Match(run.Output);
        return new MutantRunResult(MutantStatus.Killed, failed.Success ? failed.Groups["id"].Value : null, run.Elapsed);
    }

    private async Task<Worker> StartWorkerAsync(CancellationToken cancellationToken, bool countImport = false)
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
        if (countImport)
        {
            info.Environment["MUTATE_COUNT_IMPORT"] = "1";
        }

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

        if (countImport && ready.Value.TryGetProperty("counts", out JsonElement counts))
        {
            _importCounts = Counts(counts);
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

    /// <summary>The file part of a pytest node id (<c>tests/test_calc.py::TestX::test_y</c>), relative to the rootdir.</summary>
    internal static string TestFile(string nodeId)
    {
        int separator = nodeId.IndexOf("::", StringComparison.Ordinal);
        return separator < 0 ? nodeId : nodeId[..separator];
    }

    /// <summary>
    /// A hash of a test file's text, so a cached verdict is reused only while the file that declares the test is
    /// unchanged (as for JavaScript); null when it cannot be read, which makes the mutant run again.
    /// </summary>
    private static string? Fingerprint(string file)
    {
        try
        {
            return File.Exists(file) ? ResultCache.HashText(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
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

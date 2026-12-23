using System.Diagnostics;
using System.IO.Hashing;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using MutateNet.Core;

namespace MutateNet.JavaScript;

/// <summary>Settings for <see cref="JavaScriptTestRunner"/>.</summary>
public sealed class JavaScriptTestRunnerOptions
{
    /// <summary>The engine to run.</summary>
    public required NodeEngine Engine { get; init; }

    /// <summary>The project folder (where package.json and the test runner's config are).</summary>
    public required string ProjectDirectory { get; init; }

    /// <summary>The same file and mutator filter the language module used, so mutant ids agree.</summary>
    public MutationFilter Filter { get; init; } = MutationFilter.All;

    /// <summary>The number of mutants the language module found; every test process must find the same.</summary>
    public int? ExpectedMutants { get; init; }

    /// <summary>The runner that runs a shell command for every mutant.</summary>
    public const string CommandRunner = "command";

    /// <summary>The test runners mutate-js can drive.</summary>
    public static IReadOnlyList<string> Runners { get; } = ["vitest", "jest", "mocha", "jasmine", "karma", "cucumber", "tap", CommandRunner];

    /// <summary>The test runner, one of <see cref="Runners"/>; null picks it from the project's package.json.</summary>
    public string? Runner { get; init; }

    /// <summary>Says why the runner found in package.json cannot be used, or null when it can; checked before any test runs.</summary>
    public Func<string, string?>? RunnerProblem { get; init; }

    /// <summary>Mocha, Jasmine, Karma, Cucumber: the runner's config file, relative to the project; null lets the runner find it.</summary>
    public string? RunnerConfig { get; init; }

    /// <summary>The command runner's shell command; null is <c>npm test</c>.</summary>
    public string? Command { get; init; }

    /// <summary>Tap: globs of the test files; empty takes the usual places.</summary>
    public IReadOnlyList<string> TestFiles { get; init; } = [];

    /// <summary>Mocha, Jasmine, Karma, Cucumber, Tap: Node.js options for the test processes.</summary>
    public IReadOnlyList<string> NodeArguments { get; init; } = [];

    /// <summary>The engine arguments that select and configure the test runner.</summary>
    internal IEnumerable<string> RunnerArguments() =>
    [
        .. Runner is { } runner ? new[] { "--runner", runner } : [],
        .. RunnerConfig is { } config ? new[] { "--runner-config", config } : [],
        .. Command is { } command ? new[] { "--command", command } : [],
        .. TestFiles.SelectMany(glob => new[] { "--test-file", glob }),
        .. NodeArguments.SelectMany(argument => new[] { "--node-arg", argument }),
    ];

    /// <summary>How many warm test processes run mutants at once.</summary>
    public int Concurrency { get; init; } = Math.Max(1, Environment.ProcessorCount / 2);

    /// <summary>How many the scheduler may ask for later (<see cref="SchedulerOptions.AddWhenIdle"/>); null or less: <see cref="Concurrency"/>.</summary>
    public int? MaxConcurrency { get; init; }

    /// <summary>The limit for starting the test runner and for the coverage pass.</summary>
    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromMinutes(2);
}

/// <summary>
/// Runs a JavaScript project's tests against mutants. Each process is a warm mutate-js test server: for Vitest
/// a warm Vitest instance with a Vite plugin, for Jest in-band <c>runCLI</c> calls with a wrapping transformer and
/// environment. Mocha, Jasmine, Cucumber and Karma run in a warm worker of the server, and Tap files and commands in
/// a process per run, on an instrumented copy of the project. Either way every source file has all of its mutants
/// in place, and the runner switches the active mutant per run. A process is replaced only after a timeout or a crash.
/// </summary>
public sealed class JavaScriptTestRunner : ITestRunner
{
    private readonly JavaScriptTestRunnerOptions _options;
    private readonly Channel<TestServerProcess> _idle = Channel.CreateUnbounded<TestServerProcess>();
    private readonly List<TestServerProcess> _all = [];
    private readonly Lock _lock = new();
    private readonly Dictionary<string, string> _testFiles = new(StringComparer.Ordinal);
    private int _starting;

    /// <summary>Creates a runner. Nothing starts until the first call.</summary>
    public JavaScriptTestRunner(JavaScriptTestRunnerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <summary>Processes started so far, replacements included.</summary>
    public int ProcessesStarted { get; private set; }

    /// <summary>The test framework in use (one of <see cref="JavaScriptTestRunnerOptions.Runners"/>), once a process has started.</summary>
    public string? Runner { get; private set; }

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        TestServerProcess process = await RentAsync(cancellationToken).ConfigureAwait(false);
        bool keep = false;
        try
        {
            using JsonDocument answer = await process.SendAsync(w => w.WriteString("cmd", "coverage"), _options.StartTimeout, cancellationToken).ConfigureAwait(false);
            JsonElement root = answer.RootElement;
            string[] errors = root.TryGetProperty("errors", out JsonElement e) ? [.. e.EnumerateArray().Select(x => x.GetString() ?? "")] : [];
            if (errors.Length > 0)
            {
                throw new TestServerFailedException("Test files failed to load with no mutant active: " + string.Join("; ", errors.Take(5)));
            }

            var fingerprints = new Dictionary<string, string?>(StringComparer.Ordinal);
            var tests = new List<TestCoverage>();
            foreach (JsonElement test in root.GetProperty("tests").EnumerateArray())
            {
                string id = test.GetProperty("id").GetString()!;
                string name = test.GetProperty("name").GetString()!;
                // A browser test or a command has no file to show; the engine then sends a fingerprint of its own.
                string? file = test.GetProperty("file").GetString();
                string state = test.GetProperty("state").GetString() ?? "";
                string? fingerprint = test.TryGetProperty("fingerprint", out JsonElement sent) ? sent.GetString() : null;
                if (file is not null)
                {
                    _testFiles[id] = file;
                    if (fingerprint is null && !fingerprints.TryGetValue(file, out fingerprint))
                    {
                        fingerprints[file] = fingerprint = Fingerprint(file);
                    }

                    name = $"{Path.GetRelativePath(_options.ProjectDirectory, file).Replace('\\', '/')} > {name}";
                }

                tests.Add(new TestCoverage(
                    id,
                    name,
                    Passed: state is "passed" or "skipped" or "pending",
                    TimeSpan.FromMilliseconds(test.GetProperty("duration").GetDouble()),
                    [.. test.GetProperty("hits").EnumerateArray().Select(h => h.GetInt32())],
                    fingerprint,
                    file is null ? null : Path.GetFullPath(file),
                    Ints(test, "hitCounts")));
            }

            int[] staticHits = [.. root.GetProperty("staticHits").EnumerateArray().Select(h => h.GetInt32())];
            keep = true;
            return new CoverageResult(tests, staticHits, Ints(root, "staticHitCounts"));
        }
        finally
        {
            await ReturnAsync(process, keep).ConfigureAwait(false);
        }
    }

    /// <summary>Runs the given tests with one mutant active and stops at the first failure.</summary>
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost: false, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// <paramref name="freshHost"/> goes to the server, which starts a new worker for Mocha, Jasmine and Cucumber. The
    /// others load the test files and the code under test again for every run, so code that runs on import already
    /// sees the mutant in a warm process. Past <paramref name="hitLimit"/> the runtime switch throws out of the loop
    /// and the process stays warm, unless a test command does not end soon after: then the process is replaced.
    /// </remarks>
    public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        TestServerProcess process;
        try
        {
            process = await RentAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (TestServerFailedException)
        {
            return new MutantRunResult(MutantStatus.RuntimeError, null, TimeSpan.Zero);
        }

        bool keep = true;
        long start = Stopwatch.GetTimestamp();
        try
        {
            using JsonDocument answer = await process.SendAsync(
                w =>
                {
                    w.WriteString("cmd", "run");
                    w.WriteNumber("mutant", mutantId);
                    if (hitLimit > 0)
                    {
                        w.WriteNumber("hitLimit", hitLimit);
                    }

                    if (freshHost)
                    {
                        w.WriteBoolean("fresh", true);
                    }

                    w.WriteStartArray("tests");
                    foreach (string id in testIds)
                    {
                        w.WriteStartObject();
                        w.WriteString("id", id);
                        if (_testFiles.TryGetValue(id, out string? file))
                        {
                            w.WriteString("file", file);
                        }

                        w.WriteEndObject();
                    }

                    w.WriteEndArray();
                },
                timeout,
                cancellationToken).ConfigureAwait(false);
            TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
            JsonElement root = answer.RootElement;
            if (root.TryGetProperty("hitLimit", out JsonElement limited) && limited.ValueKind == JsonValueKind.True)
            {
                if (root.TryGetProperty("busy", out JsonElement busy) && busy.ValueKind == JsonValueKind.True)
                {
                    // The command is still running: only stopping the whole process tree ends it.
                    process.Kill();
                    keep = false;
                }

                return new MutantRunResult(MutantStatus.HitLimit, null, elapsed, MutantRunResult.HitLimitReason(hitLimit));
            }

            if (root.TryGetProperty("killedBy", out JsonElement killer) && killer.ValueKind == JsonValueKind.String)
            {
                return new MutantRunResult(MutantStatus.Killed, killer.GetString(), elapsed);
            }

            return root.GetProperty("ran").GetInt32() == 0
                ? new MutantRunResult(MutantStatus.RuntimeError, null, elapsed)
                : new MutantRunResult(MutantStatus.Survived, null, elapsed);
        }
        catch (TestServerTimeoutException)
        {
            keep = false;
            return new MutantRunResult(MutantStatus.Timeout, null, timeout);
        }
        catch (TestServerFailedException)
        {
            keep = false;
            return new MutantRunResult(MutantStatus.RuntimeError, null, Stopwatch.GetElapsedTime(start));
        }
        finally
        {
            await ReturnAsync(process, keep).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        TestServerProcess[] processes;
        lock (_lock)
        {
            processes = [.. _all];
            _all.Clear();
        }

        _idle.Writer.TryComplete();
        await Task.WhenAll(processes.Select(p => p.DisposeAsync().AsTask())).ConfigureAwait(false);
    }

    /// <summary>An array of ints, or null when the engine did not send it (an older engine).</summary>
    private static int[]? Ints(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement array) && array.ValueKind == JsonValueKind.Array
            ? [.. array.EnumerateArray().Select(h => h.GetInt32())]
            : null;

    /// <summary>A hash of a test file's text: a cached verdict is reused only while the test file is unchanged.</summary>
    private static string? Fingerprint(string file)
    {
        try
        {
            byte[] hash = XxHash128.Hash(Encoding.UTF8.GetBytes(File.ReadAllText(file).ReplaceLineEndings("\n")));
            return Convert.ToHexStringLower(hash);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private async Task<TestServerProcess> RentAsync(CancellationToken cancellationToken)
    {
        if (_idle.Reader.TryRead(out TestServerProcess? idle))
        {
            return idle;
        }

        bool start;
        lock (_lock)
        {
            start = _all.Count + _starting < Math.Max(_options.Concurrency, _options.MaxConcurrency ?? 0);
            if (start)
            {
                _starting++;
            }
        }

        if (!start)
        {
            return await _idle.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            TestServerProcess process = await TestServerProcess.StartAsync(
                _options.Engine,
                _options.ProjectDirectory,
                [.. NodeEngine.FilterArguments(_options.ProjectDirectory, _options.Filter), .. _options.RunnerArguments()],
                _options.StartTimeout,
                cancellationToken).ConfigureAwait(false);
            if (_options.RunnerProblem?.Invoke(process.Runner) is { } problem)
            {
                await process.DisposeAsync().ConfigureAwait(false);
                throw new TestServerFailedException(problem);
            }

            if (_options.ExpectedMutants is { } expected && process.Mutants != expected)
            {
                await process.DisposeAsync().ConfigureAwait(false);
                throw new TestServerFailedException($"The test runner found {process.Mutants} mutants, but the analysis found {expected}. Did the sources change during the run?");
            }

            lock (_lock)
            {
                _all.Add(process);
                ProcessesStarted++;
                Runner = process.Runner;
            }

            return process;
        }
        finally
        {
            lock (_lock)
            {
                _starting--;
            }
        }
    }

    private async Task ReturnAsync(TestServerProcess process, bool keep)
    {
        if (keep)
        {
            _idle.Writer.TryWrite(process);
            return;
        }

        lock (_lock)
        {
            _all.Remove(process);
        }

        await process.DisposeAsync().ConfigureAwait(false);
    }
}

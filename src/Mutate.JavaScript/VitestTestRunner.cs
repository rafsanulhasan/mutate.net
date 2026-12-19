using System.Diagnostics;
using System.IO.Hashing;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using MutateNet.Core;

namespace MutateNet.JavaScript;

/// <summary>Settings for <see cref="VitestTestRunner"/>.</summary>
public sealed class VitestTestRunnerOptions
{
    /// <summary>The engine to run.</summary>
    public required NodeEngine Engine { get; init; }

    /// <summary>The project folder (where package.json and the Vitest config are).</summary>
    public required string ProjectDirectory { get; init; }

    /// <summary>The same file and mutator filter the language module used, so mutant ids agree.</summary>
    public MutationFilter Filter { get; init; } = MutationFilter.All;

    /// <summary>The number of mutants the language module found; every Vitest process must find the same.</summary>
    public int? ExpectedMutants { get; init; }

    /// <summary>How many warm Vitest processes run mutants at once.</summary>
    public int Concurrency { get; init; } = Math.Max(1, Environment.ProcessorCount / 2);

    /// <summary>The limit for starting Vitest and for the coverage pass.</summary>
    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromMinutes(2);
}

/// <summary>
/// Runs a project's Vitest tests against mutants. Each process is a warm Vitest instance with the mutate-js Vite
/// plugin, which serves every source file with all of its mutants in place; the runner switches the active mutant
/// per run. Vitest loads the test files and the code they import again for every run, so code that runs on import
/// sees the mutant without a new process. A process is replaced only after a timeout or a crash.
/// </summary>
public sealed class VitestTestRunner : ITestRunner
{
    private readonly VitestTestRunnerOptions _options;
    private readonly Channel<VitestProcess> _idle = Channel.CreateUnbounded<VitestProcess>();
    private readonly List<VitestProcess> _all = [];
    private readonly Lock _lock = new();
    private readonly Dictionary<string, string> _testFiles = new(StringComparer.Ordinal);
    private int _starting;

    /// <summary>Creates a runner. Nothing starts until the first call.</summary>
    public VitestTestRunner(VitestTestRunnerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <summary>Processes started so far, replacements included.</summary>
    public int ProcessesStarted { get; private set; }

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        VitestProcess process = await RentAsync(cancellationToken).ConfigureAwait(false);
        bool keep = false;
        try
        {
            using JsonDocument answer = await process.SendAsync(w => w.WriteString("cmd", "coverage"), _options.StartTimeout, cancellationToken).ConfigureAwait(false);
            JsonElement root = answer.RootElement;
            string[] errors = root.TryGetProperty("errors", out JsonElement e) ? [.. e.EnumerateArray().Select(x => x.GetString() ?? "")] : [];
            if (errors.Length > 0)
            {
                throw new VitestFailedException("Test files failed to load with no mutant active: " + string.Join("; ", errors.Take(5)));
            }

            var fingerprints = new Dictionary<string, string?>(StringComparer.Ordinal);
            var tests = new List<TestCoverage>();
            foreach (JsonElement test in root.GetProperty("tests").EnumerateArray())
            {
                string id = test.GetProperty("id").GetString()!;
                string file = test.GetProperty("file").GetString()!;
                string state = test.GetProperty("state").GetString() ?? "";
                _testFiles[id] = file;
                if (!fingerprints.TryGetValue(file, out string? fingerprint))
                {
                    fingerprints[file] = fingerprint = Fingerprint(file);
                }

                string relative = Path.GetRelativePath(_options.ProjectDirectory, file).Replace('\\', '/');
                tests.Add(new TestCoverage(
                    id,
                    $"{relative} > {test.GetProperty("name").GetString()}",
                    Passed: state is "passed" or "skipped" or "pending",
                    TimeSpan.FromMilliseconds(test.GetProperty("duration").GetDouble()),
                    [.. test.GetProperty("hits").EnumerateArray().Select(h => h.GetInt32())],
                    fingerprint,
                    Path.GetFullPath(file)));
            }

            int[] staticHits = [.. root.GetProperty("staticHits").EnumerateArray().Select(h => h.GetInt32())];
            keep = true;
            return new CoverageResult(tests, staticHits);
        }
        finally
        {
            await ReturnAsync(process, keep).ConfigureAwait(false);
        }
    }

    /// <summary>Runs the given tests with one mutant active and stops at the first failure.</summary>
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost: false, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// <paramref name="freshHost"/> is not needed: Vitest imports the test files and the code under test again for
    /// every run, so code that runs on import already sees the mutant in a warm process.
    /// </remarks>
    public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        VitestProcess process;
        try
        {
            process = await RentAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (VitestFailedException)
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
            if (root.TryGetProperty("killedBy", out JsonElement killer) && killer.ValueKind == JsonValueKind.String)
            {
                return new MutantRunResult(MutantStatus.Killed, killer.GetString(), elapsed);
            }

            return root.GetProperty("ran").GetInt32() == 0
                ? new MutantRunResult(MutantStatus.RuntimeError, null, elapsed)
                : new MutantRunResult(MutantStatus.Survived, null, elapsed);
        }
        catch (VitestTimeoutException)
        {
            keep = false;
            return new MutantRunResult(MutantStatus.Timeout, null, timeout);
        }
        catch (VitestFailedException)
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
        VitestProcess[] processes;
        lock (_lock)
        {
            processes = [.. _all];
            _all.Clear();
        }

        _idle.Writer.TryComplete();
        await Task.WhenAll(processes.Select(p => p.DisposeAsync().AsTask())).ConfigureAwait(false);
    }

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

    private async Task<VitestProcess> RentAsync(CancellationToken cancellationToken)
    {
        if (_idle.Reader.TryRead(out VitestProcess? idle))
        {
            return idle;
        }

        bool start;
        lock (_lock)
        {
            start = _all.Count + _starting < _options.Concurrency;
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
            VitestProcess process = await VitestProcess.StartAsync(
                _options.Engine,
                _options.ProjectDirectory,
                NodeEngine.FilterArguments(_options.ProjectDirectory, _options.Filter),
                _options.StartTimeout,
                cancellationToken).ConfigureAwait(false);
            if (_options.ExpectedMutants is { } expected && process.Mutants != expected)
            {
                await process.DisposeAsync().ConfigureAwait(false);
                throw new VitestFailedException($"Vitest found {process.Mutants} mutants, but the analysis found {expected}. Did the sources change during the run?");
            }

            lock (_lock)
            {
                _all.Add(process);
                ProcessesStarted++;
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

    private async Task ReturnAsync(VitestProcess process, bool keep)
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

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Php;

/// <summary>Settings for <see cref="PhpTestRunner"/>.</summary>
public sealed class PhpTestRunnerOptions
{
    /// <summary>The engine (for PHP).</summary>
    public required PhpEngine Engine { get; init; }

    /// <summary>The instrumented copy of the project; the tests run there.</summary>
    public required string SandboxDirectory { get; init; }

    /// <summary>The folder with mutate.net's PHP files.</summary>
    public required string RuntimeDirectory { get; init; }

    /// <summary>Composer's autoloader, relative to the project.</summary>
    public string AutoloadFile { get; init; } = "vendor/autoload.php";

    /// <summary>Run every mutant in a PHP process of its own, also where PHP can fork.</summary>
    public bool NoFork { get; init; }

    /// <summary>Which tests to run; null for all. A test's groups are its categories, and names have dots for <c>\</c> and <c>::</c>.</summary>
    public TestFilter? TestFilter { get; init; }

    /// <summary>The limit for the coverage pass and for the start of a worker.</summary>
    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromMinutes(10);
}

/// <summary>
/// Runs a PHP project's tests with PHPUnit against mutants. The coverage pass runs the whole suite once and records the
/// mutants each test reaches; it needs neither Xdebug nor PCOV. Where PHP can fork (the pcntl and posix extensions:
/// Linux and macOS), workers load the project's classes once and fork for each mutant, so every mutant gets a clean
/// process that is ready at once. Elsewhere, and for code that runs while files are loaded, each mutant gets a new one.
/// </summary>
public sealed class PhpTestRunner : ITestRunner
{
    private readonly PhpTestRunnerOptions _options;
    private readonly string _script;
    private readonly string _classes;
    private readonly ConcurrentBag<TestWorker> _idle = [];
    private readonly HashSet<int> _static = [];
    private readonly Dictionary<string, string[]> _needs = new(StringComparer.Ordinal);
    private int _testCount;
    private int _files;
    private int _workers;
    private bool _strict;

    /// <summary>Creates a runner.</summary>
    public PhpTestRunner(PhpTestRunnerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _script = Path.Combine(options.RuntimeDirectory, "mutate_phpunit.php");
        _classes = Path.Combine(options.RuntimeDirectory, "classes.json");
    }

    /// <summary>Whether mutants run in forks of warm workers; known after the coverage pass.</summary>
    public bool Forks { get; private set; }

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        string result = Path.Combine(_options.RuntimeDirectory, "coverage.json");
        string hits = Path.Combine(_options.RuntimeDirectory, "hits");
        File.Delete(result);
        if (Directory.Exists(hits))
        {
            Directory.Delete(hits, recursive: true);
        }

        Directory.CreateDirectory(hits);
        Dictionary<string, string?> environment = ProcessEnvironment();
        environment["MUTATE_COVERAGE_DIR"] = hits;
        environment["MUTATE_MAIN"] = "1";
        ProcessResult run = await ProcessRunner.RunAsync(_options.Engine.PhpPath, [_script, "coverage", result], _options.SandboxDirectory, environment, _options.StartTimeout, cancellationToken).ConfigureAwait(false);
        if (!File.Exists(result))
        {
            throw new TreeRunFailedException(run.TimedOut
                ? $"PHPUnit did not finish within {_options.StartTimeout.TotalMinutes:0} minutes."
                : $"PHPUnit could not run the tests (exit code {run.ExitCode}): {TreeBuild.Tail(run.Output + run.Error)}");
        }

        using JsonDocument document = JsonDocument.Parse(await File.ReadAllTextAsync(result, cancellationToken).ConfigureAwait(false));
        JsonElement root = document.RootElement;
        _strict = root.GetProperty("exit").GetInt32() == 0;
        await File.WriteAllTextAsync(_classes, root.GetProperty("loaded").GetRawText(), cancellationToken).ConfigureAwait(false);
        Dictionary<string, Dictionary<int, int>> ofClass = Properties(root.GetProperty("classes")).ToDictionary(c => c.Name, c => Counts(c.Value), StringComparer.Ordinal);
        var fingerprints = new Dictionary<string, string?>(StringComparer.Ordinal);
        var tests = new List<TestCoverage>();
        foreach (JsonProperty test in Properties(root.GetProperty("tests")))
        {
            _needs[test.Name] = [.. test.Value.GetProperty("needs").EnumerateArray().Select(n => n.GetString()!)];
            if (_options.TestFilter is { } filter && !filter.Matches(InfoOf(test)))
            {
                continue;
            }

            string file = test.Value.GetProperty("file").GetString()!;
            if (!fingerprints.TryGetValue(file, out string? fingerprint))
            {
                fingerprints[file] = fingerprint = Fingerprint(file);
            }

            // What setUpBeforeClass reached counts for every test of the class: each run of one of them runs it again.
            Dictionary<int, int> counts = Counts(test.Value.GetProperty("hits"));
            foreach ((int mutant, int count) in ofClass.GetValueOrDefault(test.Value.GetProperty("class").GetString()!, []))
            {
                counts[mutant] = (int)Math.Min(int.MaxValue, (long)counts.GetValueOrDefault(mutant) + count);
            }

            tests.Add(new TestCoverage(
                test.Name,
                test.Name,
                test.Value.GetProperty("passed").GetBoolean(),
                TimeSpan.FromSeconds(test.Value.GetProperty("duration").GetDouble()),
                [.. counts.Keys],
                fingerprint,
                file,
                [.. counts.Values]));
        }

        if (_options.TestFilter is not null && tests.Count == 0)
        {
            throw new NoTestsSelectedException(_needs.Count);
        }

        _testCount = _needs.Count;
        Dictionary<int, int> statics = Counts(root.GetProperty("static"));
        _static.UnionWith(statics.Keys);
        TimeSpan overhead = await ChooseAsync(tests, cancellationToken).ConfigureAwait(false);
        return new CoverageResult(tests, [.. statics.Keys], [.. statics.Values]) { RunOverhead = overhead };
    }

    /// <summary>What a test filter sees of a test.</summary>
    internal static TestInfo InfoOf(JsonProperty test)
    {
        string name = test.Name.Replace('\\', '.').Replace("::", ".", StringComparison.Ordinal);
        return new TestInfo(
            name,
            test.Name,
            [.. test.Value.GetProperty("groups").EnumerateArray().Select(g => new KeyValuePair<string, string>("Category", g.GetString()!))],
            name[..name.LastIndexOf('.')]);
    }

    /// <summary>
    /// Runs one passing test without a mutant in a fork. Workers are only used when that works; the time it takes beyond
    /// the test's own is the cost of a run.
    /// </summary>
    private async Task<TimeSpan> ChooseAsync(IReadOnlyList<TestCoverage> tests, CancellationToken cancellationToken)
    {
        if (tests.Where(t => t.Passed).MinBy(t => t.Duration) is not { } probe)
        {
            return TimeSpan.Zero;
        }

        if (!_options.NoFork)
        {
            ProcessResult can = await ProcessRunner.RunAsync(
                _options.Engine.PhpPath, ["-r", "exit(function_exists('pcntl_fork') && function_exists('posix_setsid') ? 0 : 3);"], _options.SandboxDirectory, ProcessEnvironment(), TimeSpan.FromMinutes(1), cancellationToken).ConfigureAwait(false);
            if (can.ExitCode == 0)
            {
                Forks = true;
                MutantRunResult forked = await RunMutantAsync(0, [probe.TestId], TimeSpan.FromMinutes(1), freshHost: false, cancellationToken).ConfigureAwait(false);
                if (forked.Status == MutantStatus.Survived)
                {
                    return Beyond(forked, probe);
                }

                Forks = false;
            }
        }

        MutantRunResult alone = await RunMutantAsync(0, [probe.TestId], TimeSpan.FromMinutes(1), freshHost: true, cancellationToken).ConfigureAwait(false);
        return Beyond(alone, probe);

        static TimeSpan Beyond(MutantRunResult run, TestCoverage probe) => run.Duration > probe.Duration ? run.Duration - probe.Duration : TimeSpan.Zero;
    }

    /// <inheritdoc />
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        if (testIds.Count == 0)
        {
            return new MutantRunResult(MutantStatus.Survived, null, TimeSpan.Zero);
        }

        IReadOnlyList<string> tests = WithNeeded(testIds);
        string request = JsonSerializer.Serialize(new
        {
            mutant = mutantId,
            tests = tests.Count >= _testCount ? null : tests,
            hitLimit,
            timeout = Math.Max(0.001, timeout.TotalSeconds),
            strict = _strict,
        });
        long start = Stopwatch.GetTimestamp();
        string? answer = freshHost || !Forks || _static.Contains(mutantId)
            ? await RunAloneAsync(request, timeout, cancellationToken).ConfigureAwait(false)
            : await RunForkedAsync(request, timeout, cancellationToken).ConfigureAwait(false);
        TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
        if (answer is null)
        {
            // The mutant ended the process: a fatal error, or a call of exit.
            return new MutantRunResult(MutantStatus.Killed, null, elapsed);
        }

        using JsonDocument document = JsonDocument.Parse(answer);
        return document.RootElement.GetProperty("status").GetString() switch
        {
            "survived" => new MutantRunResult(MutantStatus.Survived, null, elapsed),
            "timeout" => new MutantRunResult(MutantStatus.Timeout, null, timeout),
            "hit-limit" => new MutantRunResult(MutantStatus.HitLimit, null, elapsed, MutantRunResult.HitLimitReason(hitLimit)),
            _ => new MutantRunResult(MutantStatus.Killed, document.RootElement.GetProperty("test").GetString(), elapsed),
        };
    }

    /// <summary>The tests with those they depend on (<c>#[Depends]</c>): PHPUnit skips a test when one of them did not run.</summary>
    internal IReadOnlyList<string> WithNeeded(IReadOnlyList<string> testIds)
    {
        var all = new HashSet<string>(testIds, StringComparer.Ordinal);
        var left = new Queue<string>(testIds);
        while (left.TryDequeue(out string? test))
        {
            foreach (string needed in _needs.GetValueOrDefault(test, []).Where(n => _needs.ContainsKey(n) && all.Add(n)))
            {
                left.Enqueue(needed);
            }
        }

        return all.Count == testIds.Count ? testIds : [.. all];
    }

    private const string TimedOut = """{"status":"timeout"}""";

    private async Task<string?> RunAloneAsync(string request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        string name = Path.Combine(_options.RuntimeDirectory, "run-" + Interlocked.Increment(ref _files).ToString(CultureInfo.InvariantCulture));
        (string input, string output) = (name + ".request.json", name + ".answer.json");
        File.Delete(output);
        try
        {
            await File.WriteAllTextAsync(input, request, cancellationToken).ConfigureAwait(false);
            ProcessResult run = await ProcessRunner.RunAsync(_options.Engine.PhpPath, [_script, "once", input, output], _options.SandboxDirectory, ProcessEnvironment(), timeout, cancellationToken).ConfigureAwait(false);
            return File.Exists(output) ? await File.ReadAllTextAsync(output, cancellationToken).ConfigureAwait(false) : run.TimedOut ? TimedOut : null;
        }
        finally
        {
            File.Delete(input);
            File.Delete(output);
        }
    }

    private async Task<string?> RunForkedAsync(string request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        TestWorker worker = _idle.TryTake(out TestWorker? idle) ? idle : await StartWorkerAsync(cancellationToken).ConfigureAwait(false);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // The worker stops its fork at the time limit itself; this is for a worker that hangs.
        limit.CancelAfter(timeout + TimeSpan.FromSeconds(10));
        string? answer = null;
        try
        {
            answer = await worker.SendAsync(request, limit.Token).ConfigureAwait(false) ? await worker.ReadAsync(limit.Token).ConfigureAwait(false) : null;
            return answer;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return TimedOut;
        }
        finally
        {
            if (answer is null)
            {
                await worker.StopAsync().ConfigureAwait(false);
            }
            else
            {
                _idle.Add(worker);
            }
        }
    }

    private async Task<TestWorker> StartWorkerAsync(CancellationToken cancellationToken)
    {
        Dictionary<string, string?> environment = ProcessEnvironment();
        // As paratest does, so that tests can use a database of their own per process.
        environment["TEST_TOKEN"] = Interlocked.Increment(ref _workers).ToString(CultureInfo.InvariantCulture);
        TestWorker worker = TestWorker.Start(_options.Engine.PhpPath, [_script, "serve", _classes], _options.SandboxDirectory, environment);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_options.StartTimeout);
        string? ready = null;
        try
        {
            ready = await worker.ReadAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Said below.
        }

        if (ready is null)
        {
            await worker.StopAsync().ConfigureAwait(false);
            throw new TreeRunFailedException($"A PHPUnit worker did not start: {TreeBuild.Tail(worker.Log)}");
        }

        return worker;
    }

    private Dictionary<string, string?> ProcessEnvironment()
    {
        Dictionary<string, string?> environment = PhpEngine.ProcessEnvironment(_options.RuntimeDirectory);
        environment["MUTATE_AUTOLOAD"] = _options.AutoloadFile;
        return environment;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        while (_idle.TryTake(out TestWorker? worker))
        {
            await worker.StopAsync().ConfigureAwait(false);
        }
    }

    /// <summary>PHP writes an empty map as an empty list.</summary>
    internal static JsonProperty[] Properties(JsonElement map) => map.ValueKind == JsonValueKind.Object ? [.. map.EnumerateObject()] : [];

    /// <summary>How often each mutant was reached; a map whose keys happen to be 0, 1, 2, ... comes as a list.</summary>
    private static Dictionary<int, int> Counts(JsonElement counts) =>
        counts.ValueKind == JsonValueKind.Array
            ? counts.EnumerateArray().Select((c, i) => (c, i)).ToDictionary(p => p.i, p => Count(p.c))
            : counts.EnumerateObject().ToDictionary(c => int.Parse(c.Name, CultureInfo.InvariantCulture), c => Count(c.Value));

    private static int Count(JsonElement value) => value.TryGetInt32(out int count) ? count : int.MaxValue;

    private static string? Fingerprint(string file)
    {
        try
        {
            return ResultCache.HashText(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

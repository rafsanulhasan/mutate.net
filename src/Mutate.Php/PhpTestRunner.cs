using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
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

    /// <summary>How much longer than a run's time limit a worker gets: it stops its fork at the limit itself, so this is for a worker that hangs.</summary>
    internal TimeSpan Grace { get; init; } = TimeSpan.FromSeconds(10);
}

/// <summary>
/// Runs a PHP project's tests with PHPUnit against mutants. The coverage pass runs the whole suite once and records the
/// mutants each test reaches; it needs neither Xdebug nor PCOV. Where PHP can fork (the pcntl and posix extensions:
/// Linux and macOS), one process loads the project's classes, starts PHPUnit up to its first test and forks for each mutant,
/// so every mutant gets a clean process that is ready at once. Elsewhere, and for code that runs while files are loaded, each mutant gets a new one.
/// </summary>
public sealed class PhpTestRunner : ITestRunner
{
    private readonly PhpTestRunnerOptions _options;
    private readonly string _script;
    private readonly string _classes;
    private readonly string _packages;
    private readonly string _tests;
    private readonly Server _warm;

    /// <summary>For mutants in code that runs while a file is loaded: it has loaded nothing of the project.</summary>
    private readonly Server _bare;

    /// <summary>A run that starts PHPUnit itself shares little memory with the others and is busy from start to end, so more than one per core only costs memory.</summary>
    private readonly SemaphoreSlim _alone = new(Environment.ProcessorCount);
    private readonly Dictionary<string, int> _positions = new(StringComparer.Ordinal);
    private readonly HashSet<int> _static = [];
    private readonly Dictionary<string, string[]> _needs = new(StringComparer.Ordinal);
    private int _testCount;
    private int _files;
    private bool _strict;
    /// <summary>Most mutants of a second look keep a core busy for its whole time and fill memory until its end, so only half the cores do that.</summary>
    private readonly SemaphoreSlim _looking = new(Math.Max(1, Environment.ProcessorCount / 2));
    private long _memory;
    private readonly ConcurrentDictionary<int, bool> _overMemory = new();
    private readonly Dictionary<string, long> _reached = new(StringComparer.Ordinal);
    private long _reachedOnLoad;

    /// <summary>Creates a runner.</summary>
    public PhpTestRunner(PhpTestRunnerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _script = Path.Combine(options.RuntimeDirectory, "mutate_phpunit.php");
        _classes = Path.Combine(options.RuntimeDirectory, "classes.json");
        _packages = Path.Combine(options.RuntimeDirectory, "packages.json");
        _tests = Path.Combine(options.RuntimeDirectory, "tests.json");
        _warm = new Server([_script, "serve", _classes, _tests]);
        _bare = new Server([_script, "bare", _packages, _tests]);
    }

    /// <summary>Whether mutants run in forks of warm workers; known after the coverage pass.</summary>
    public bool Forks { get; private set; }

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        await OffContext.Leave();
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
        ProcessResult run = await ProcessRunner.RunAsync(_options.Engine.PhpPath, [_script, "coverage", result], _options.SandboxDirectory, environment, _options.StartTimeout, cancellationToken);
        if (!File.Exists(result))
        {
            throw new TreeRunFailedException(run.TimedOut
                ? $"PHPUnit did not finish within {_options.StartTimeout.TotalMinutes:0} minutes."
                : $"PHPUnit could not run the tests (exit code {run.ExitCode}): {TreeBuild.Tail(run.Output + run.Error)}");
        }

        using JsonDocument document = JsonDocument.Parse(await File.ReadAllTextAsync(result, cancellationToken));
        JsonElement root = document.RootElement;
        _strict = root.GetProperty("exit").GetInt32() == 0;
        _memory = Math.Max(LeastMemory, 2 * root.GetProperty("memory").GetInt64());
        await File.WriteAllTextAsync(_classes, root.GetProperty("loaded").GetRawText(), cancellationToken);
        await File.WriteAllTextAsync(_packages, root.GetProperty("packages").GetRawText(), cancellationToken);
        Dictionary<string, Dictionary<int, int>> ofClass = Properties(root.GetProperty("classes")).ToDictionary(c => c.Name, c => Counts(c.Value), StringComparer.Ordinal);
        JsonProperty[] found = Properties(root.GetProperty("tests"));
        Dictionary<string, string?> fingerprints = found.Select(FileOf).Distinct(StringComparer.Ordinal).ToDictionary(f => f, Fingerprint, StringComparer.Ordinal);
        var tests = new List<TestCoverage>();
        foreach (JsonProperty test in found)
        {
            _needs[test.Name] = [.. test.Value.GetProperty("needs").EnumerateArray().Select(n => n.GetString()!)];
            if (_options.TestFilter is { } filter && !filter.Matches(InfoOf(test)))
            {
                continue;
            }

            // What setUpBeforeClass reached counts for every test of the class: each run of one of them runs it again.
            Dictionary<int, int> counts = Counts(test.Value.GetProperty("hits"));
            foreach ((int mutant, int count) in ofClass.GetValueOrDefault(test.Value.GetProperty("class").GetString()!, []))
            {
                counts[mutant] = (int)Math.Min(int.MaxValue, (long)counts.GetValueOrDefault(mutant) + count);
            }

            _reached[test.Name] = counts.Values.Sum(count => (long)count);
            tests.Add(new TestCoverage(
                test.Name,
                test.Name,
                test.Value.GetProperty("passed").GetBoolean(),
                TimeSpan.FromSeconds(test.Value.GetProperty("duration").GetDouble()),
                [.. counts.Keys],
                fingerprints[FileOf(test)],
                FileOf(test),
                [.. counts.Values]));
        }

        if (_options.TestFilter is not null && tests.Count == 0)
        {
            throw new NoTestsSelectedException(_needs.Count);
        }

        _testCount = _needs.Count;
        foreach (string test in _needs.Keys)
        {
            _positions[test] = _positions.Count;
        }

        await File.WriteAllTextAsync(_tests, JsonSerializer.Serialize(_positions.Keys), cancellationToken);
        Dictionary<int, int> statics = Counts(root.GetProperty("static"));
        _static.UnionWith(statics.Keys);
        _reachedOnLoad = statics.Values.Sum(count => (long)count);
        TimeSpan overhead = await ChooseAsync(tests, cancellationToken);
        return new CoverageResult(tests, [.. statics.Keys], [.. statics.Values]) { RunOverhead = overhead };

        static string FileOf(JsonProperty test) => test.Value.GetProperty("file").GetString()!;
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
                _options.Engine.PhpPath, ["-r", "exit(function_exists('pcntl_fork') && function_exists('posix_setsid') ? 0 : 3);"], _options.SandboxDirectory, ProcessEnvironment(), TimeSpan.FromMinutes(1), cancellationToken);
            if (can.ExitCode == 0)
            {
                Forks = true;
                MutantRunResult forked = await ProbeAsync();
                if (forked.Status == MutantStatus.Survived)
                {
                    return Beyond(forked);
                }

                Forks = false;
            }
        }

        return Beyond(await ProbeAsync());

        Task<MutantRunResult> ProbeAsync() => RunMutantAsync(0, [probe.TestId], TimeSpan.FromMinutes(1), freshHost: false, cancellationToken);

        TimeSpan Beyond(MutantRunResult run) => TimeSpan.FromTicks(Math.Max(0, (run.Duration - probe.Duration).Ticks));
    }

    /// <inheritdoc />
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit, _memory, 1, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// As with the time limit, only a mutant that the memory limit stopped gets a higher one, and by a quarter only: what grows without
    /// an end reaches any limit, and a mutant that only needs more has room left.
    /// </remarks>
    public async Task<MutantRunResult> LookAgainAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
    {
        await _looking.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit, _overMemory.ContainsKey(mutantId) ? _memory + (_memory / 4) : _memory, LoopFactor, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _looking.Release();
        }
    }

    private async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, long memory, int raised, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        await OffContext.Leave();
        if (testIds.Count == 0)
        {
            return new MutantRunResult(MutantStatus.Survived, null, TimeSpan.Zero);
        }

        IReadOnlyList<string> tests = WithNeeded(testIds);
        bool all = tests.Count >= _testCount;
        var request = new JsonObject
        {
            ["mutant"] = mutantId,
            ["tests"] = null,
            ["hitLimit"] = hitLimit,
            ["limitOfOthers"] = hitLimit > 0 ? LimitOfOthers(tests) * raised : 0,
            ["memory"] = hitLimit > 0 ? memory : 0,
            ["timeout"] = Math.Max(0.001, timeout.TotalSeconds),
            ["strict"] = _strict,
        };
        TimeSpan elapsed;
        string? answer;
        // A mutant in code that runs on load always comes as one for a fresh host; a fork of the bare server is one. Without a
        // mutant no fork leaves anything behind, and its time says how long the forks of mutants take.
        if (Forks && (!freshHost || mutantId == 0 || _static.Contains(mutantId)) && await ServerOfAsync(mutantId, cancellationToken) is { } server)
        {
            request["tests"] = all ? null : new JsonArray([.. tests.Select(t => _positions[t]).Order().Select(at => JsonValue.Create(at))]);
            (answer, elapsed) = server == _warm ? await ForkAsync() : await StartingPhpUnitAsync(ForkAsync);
        }
        else
        {
            request["tests"] = all ? null : new JsonArray([.. tests.Select(t => JsonValue.Create(t))]);
            (answer, elapsed) = await StartingPhpUnitAsync(() => TimedAsync(() => RunAloneAsync(mutantId, request.ToJsonString(), timeout, cancellationToken)));
        }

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
            "endless-loop" => new MutantRunResult(MutantStatus.HitLimit, null, elapsed, MutantRunResult.EndlessLoopReason),
            "memory-limit" => OverMemory(),
            _ => new MutantRunResult(MutantStatus.Killed, document.RootElement.GetProperty("test").GetString(), elapsed),
        };

        MutantRunResult OverMemory()
        {
            _overMemory[mutantId] = true;
            return new MutantRunResult(MutantStatus.HitLimit, null, elapsed, MemoryLimitReason(memory));
        }

        Task<(string?, TimeSpan)> ForkAsync() => TimedAsync(() => RunForkedAsync(server, request, timeout, cancellationToken));

        static async Task<(string?, TimeSpan)> TimedAsync(Func<Task<string?>> run)
        {
            long start = Stopwatch.GetTimestamp();
            string? answer = await run();
            return (answer, Stopwatch.GetElapsedTime(start));
        }

        async Task<(string?, TimeSpan)> StartingPhpUnitAsync(Func<Task<(string?, TimeSpan)>> run)
        {
            await _alone.WaitAsync(cancellationToken);
            try
            {
                return await run();
            }
            finally
            {
                _alone.Release();
            }
        }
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

        return [.. all];
    }

    /// <summary>A loop is endless when it runs this many times as often as usual, and the second look allows 100 times more than that.</summary>
    private const int LoopFactor = 100;

    /// <summary>How often other mutants may always be reached: about 10 ms of calls.</summary>
    private const long LeastOfOthers = 100_000;

    /// <summary>
    /// How often these tests may reach the mutants that are not active. A mutant can make a loop endless without being part of it, such as
    /// when it leaves out a check of the loop's input. Its own code is then reached once, but that of others in the loop without end.
    /// </summary>
    private long LimitOfOthers(IEnumerable<string> tests) =>
        Math.Max(LeastOfOthers, LoopFactor * (_reachedOnLoad + tests.Sum(t => _reached.GetValueOrDefault(t))));

    /// <summary>
    /// The least memory a mutant gets. It gets twice what all tests together take without one, as with Infection; more than
    /// that is a loop or a recursion without an end.
    /// </summary>
    internal const long LeastMemory = 16 << 20;

    /// <summary>What a report says of a mutant that takes too much memory.</summary>
    internal static string MemoryLimitReason(long bytes) =>
        string.Create(CultureInfo.InvariantCulture, $"The tests took more than {bytes >> 20} MB of memory; without the mutant they take at most half.");

    private const string TimedOut = """{"status":"timeout"}""";

    private async Task<string?> RunAloneAsync(int mutantId, string request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        string name = Path.Combine(_options.RuntimeDirectory, "run-" + Interlocked.Increment(ref _files).ToString(CultureInfo.InvariantCulture));
        (string input, string output) = (name + ".request.json", name + ".answer.json");
        File.Delete(output);
        try
        {
            await File.WriteAllTextAsync(input, request, cancellationToken);
            Dictionary<string, string?> environment = ProcessEnvironment();
            environment["MUTATE_CONSTANT"] = mutantId.ToString(CultureInfo.InvariantCulture);
            ProcessResult run = await ProcessRunner.RunAsync(_options.Engine.PhpPath, [_script, "once", input, output], _options.SandboxDirectory, environment, timeout, cancellationToken);
            return File.Exists(output) ? await File.ReadAllTextAsync(output, cancellationToken) : run.TimedOut ? TimedOut : null;
        }
        finally
        {
            File.Delete(input);
            File.Delete(output);
        }
    }

    private async Task<string?> RunForkedAsync(Server from, JsonObject request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        // A fork that ends without an answer still gets one from the server. Without one the server itself is gone, which
        // may be another mutant's doing: once more with a new one.
        for (int attempt = 1; ; attempt++)
        {
            PhpForkServer server = await StartedAsync(from, cancellationToken);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout + _options.Grace);
            try
            {
                string? answer = await server.AskAsync((JsonObject)request.DeepClone(), limit.Token);
                if (answer is not null || attempt == 2)
                {
                    return answer;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The server stops a fork at its limit, so it hangs itself.
                await server.DisposeAsync();
                return TimedOut;
            }
        }
    }

    /// <summary>The server whose forks can run a mutant; null when it needs a process of its own.</summary>
    private async Task<Server?> ServerOfAsync(int mutantId, CancellationToken cancellationToken)
    {
        foreach (Server server in _static.Contains(mutantId) ? [_bare] : new[] { _warm, _bare })
        {
            if (!(await StartedAsync(server, cancellationToken)).Settled.Contains(mutantId))
            {
                return server;
            }
        }

        return null;
    }

    /// <summary>The process that forks; a new one when it has ended.</summary>
    private async Task<PhpForkServer> StartedAsync(Server server, CancellationToken cancellationToken)
    {
        if (server.Process is { Ended: false } running)
        {
            return running;
        }

        await server.Starting.WaitAsync(cancellationToken);
        try
        {
            if (server.Process is { Ended: false } started)
            {
                return started;
            }

            if (server.Process is { } ended)
            {
                server.Process = null;
                await ended.DisposeAsync();
            }

            return server.Process = await PhpForkServer.StartAsync(
                () => TestWorker.Start(_options.Engine.PhpPath, server.Arguments, _options.SandboxDirectory, ProcessEnvironment()),
                _options.StartTimeout,
                cancellationToken);
        }
        finally
        {
            server.Starting.Release();
        }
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
        foreach (Server server in new[] { _warm, _bare })
        {
            if (server.Process is { } process)
            {
                server.Process = null;
                await process.DisposeAsync().ConfigureAwait(false);
            }

            server.Starting.Dispose();
        }

        _alone.Dispose();
        _looking.Dispose();
    }

    private sealed class Server(string[] arguments)
    {
        public string[] Arguments { get; } = arguments;

        public SemaphoreSlim Starting { get; } = new(1, 1);

        public PhpForkServer? Process { get; set; }
    }

    /// <summary>PHP writes an empty map as an empty list.</summary>
    internal static JsonProperty[] Properties(JsonElement map) => map.ValueKind == JsonValueKind.Object ? [.. map.EnumerateObject()] : [];

    /// <summary>How often each mutant was reached; a map whose keys happen to be 0, 1, 2, ... comes as a list.</summary>
    private static Dictionary<int, int> Counts(JsonElement counts) =>
        counts.ValueKind == JsonValueKind.Array
            ? counts.EnumerateArray().Select((c, i) => (c, i)).ToDictionary(p => p.i, p => Count(p.c))
            : counts.EnumerateObject().ToDictionary(c => int.Parse(c.Name, CultureInfo.InvariantCulture), c => Count(c.Value));

    private static int Count(JsonElement value) => value.TryGetInt32(out int count) ? count : int.MaxValue;

    private static string? Fingerprint(string file) => ReadableFile.Text(file) is { } text ? ResultCache.HashText(text) : null;
}

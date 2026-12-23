using System.Globalization;
using System.Text.RegularExpressions;
using MutateNet.Core;

namespace MutateNet.Go;

/// <summary>Settings for <see cref="GoTestRunner"/>.</summary>
public sealed class GoTestRunnerOptions
{
    /// <summary>The engine (for go's environment).</summary>
    public required GoEngine Engine { get; init; }

    /// <summary>The test binaries <c>go test -c</c> built, every mutant in place.</summary>
    public required IReadOnlyList<GoTestBinary> Binaries { get; init; }

    /// <summary>Where the coverage pass writes the mutants each test reaches.</summary>
    public required string CoverageDirectory { get; init; }

    /// <summary>How many test processes the coverage pass runs at once.</summary>
    public int Concurrency { get; init; } = Platform.HalfTheCores(Environment.ProcessorCount);

    /// <summary>The limit for one test in the coverage pass.</summary>
    public TimeSpan CoverageTimeout { get; init; } = TimeSpan.FromMinutes(5);
}

/// <summary>
/// Runs a Go module's tests against mutants. Each package's test binary holds every mutant; <c>MUTATE_ACTIVE</c>
/// picks one, so each run is a fresh process of an already built binary, with only the tests that reach the
/// mutant selected by <c>-test.run</c>. Go names no goroutine after its test, so the coverage pass runs each top-level
/// test on its own and records the mutants it reaches.
/// </summary>
public sealed partial class GoTestRunner : ITestRunner
{
    private readonly GoTestRunnerOptions _options;
    private readonly Dictionary<string, (int Binary, string Name)> _tests = new(StringComparer.Ordinal);
    private int _processes;

    /// <summary>Creates a runner.</summary>
    public GoTestRunner(GoTestRunnerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <summary>Test processes started so far.</summary>
    public int ProcessesStarted => _processes;

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        var work = new List<(int Binary, string Name, string File)>();
        for (int b = 0; b < _options.Binaries.Count; b++)
        {
            GoTestBinary binary = _options.Binaries[b];
            ProcessResult list = await RunAsync(binary, ["-test.list", "."], null, null, _options.CoverageTimeout, cancellationToken).ConfigureAwait(false);
            if (list.ExitCode != 0)
            {
                throw new GoRunFailedException($"{binary.ImportPath}: could not list its tests: {(list.Error + list.Output).Trim()}");
            }

            string folder = Path.Combine(_options.CoverageDirectory, b.ToString(CultureInfo.InvariantCulture));
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }

            Directory.CreateDirectory(folder);
            string[] names = [.. list.Output.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("Test", StringComparison.Ordinal) || l.StartsWith("Example", StringComparison.Ordinal) || l.StartsWith("Fuzz", StringComparison.Ordinal))];
            for (int t = 0; t < names.Length; t++)
            {
                work.Add((b, names[t], Path.Combine(folder, $"{t}.txt")));
            }
        }

        // A test's fingerprint is its package's test files: a cached verdict is reused while none of them changed.
        string?[] fingerprints = [.. _options.Binaries.Select(b => Fingerprint(b.Directory))];
        using var gate = new SemaphoreSlim(_options.Concurrency);
        Task<TestCoverage>[] runs = [.. work.Select(async w =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                GoTestBinary binary = _options.Binaries[w.Binary];
                ProcessResult run = await RunAsync(binary, ["-test.run", $"^{w.Name}$", "-test.count", "1"], null, w.File, _options.CoverageTimeout, cancellationToken).ConfigureAwait(false);
                Dictionary<int, long> hits = File.Exists(w.File)
                    ? ReadCoverage(await File.ReadAllLinesAsync(w.File, cancellationToken).ConfigureAwait(false))
                    : [];
                string id = $"{w.Binary}:{w.Name}";
                return new TestCoverage(
                    id,
                    $"{binary.ImportPath} > {w.Name}",
                    run.ExitCode == 0 && !run.TimedOut,
                    run.Elapsed,
                    [.. hits.Keys],
                    fingerprints[w.Binary],
                    HitCounts: [.. hits.Values.Select(c => (int)Math.Min(c, int.MaxValue))]);
            }
            finally
            {
                gate.Release();
            }
        })];
        TestCoverage[] tests = await Task.WhenAll(runs).ConfigureAwait(false);
        foreach ((int binary, string name, _) in work)
        {
            _tests[$"{binary}:{name}"] = (binary, name);
        }

        return new CoverageResult(tests, []);
    }

    /// <summary>The exit code of a test process that the switch ended at the hit limit.</summary>
    internal const int HitLimitExitCode = 86;

    /// <summary>
    /// Reads a coverage file: a line <c>id count</c> each time a mutant's count reaches a power of two (the highest
    /// is at least half the true count), or a bare <c>id</c> (count 1).
    /// </summary>
    internal static Dictionary<int, long> ReadCoverage(IEnumerable<string> lines)
    {
        var counts = new Dictionary<int, long>();
        foreach (string line in lines)
        {
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || id <= 0)
            {
                continue;
            }

            long count = parts.Length > 1 && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n : 1;
            counts[id] = Math.Max(counts.GetValueOrDefault(id), count);
        }

        return counts;
    }

    /// <inheritdoc />
    /// <remarks>Every run is a fresh process, so <paramref name="freshHost"/> changes nothing.</remarks>
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// Every run is a fresh process, so <paramref name="freshHost"/> changes nothing. <c>MUTATE_HIT_LIMIT</c> passes
    /// <paramref name="hitLimit"/> to the switch, which ends the process with exit code 86 past it.
    /// </remarks>
    public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        TimeSpan total = TimeSpan.Zero;
        foreach (IGrouping<int, string> group in testIds.Where(_tests.ContainsKey).Select(id => _tests[id]).GroupBy(t => t.Binary, t => t.Name).OrderBy(g => g.Key))
        {
            TimeSpan left = timeout - total;
            if (left <= TimeSpan.Zero)
            {
                return new MutantRunResult(MutantStatus.Timeout, null, total);
            }

            string pattern = $"^({string.Join('|', group)})$";
            ProcessResult run = await RunAsync(_options.Binaries[group.Key], ["-test.run", pattern, "-test.count", "1", "-test.failfast"], mutantId, null, left, cancellationToken, hitLimit).ConfigureAwait(false);
            total += run.Elapsed;
            if (run.TimedOut)
            {
                return new MutantRunResult(MutantStatus.Timeout, null, timeout);
            }

            if (hitLimit > 0 && run.ExitCode == HitLimitExitCode && (run.Error + run.Output).Contains("mutate.net: hit limit reached", StringComparison.Ordinal))
            {
                return new MutantRunResult(MutantStatus.HitLimit, null, total, MutantRunResult.HitLimitReason(hitLimit));
            }

            if (run.ExitCode != 0)
            {
                Match failed = FailLine().Match(run.Output);
                return new MutantRunResult(MutantStatus.Killed, failed.Success ? $"{group.Key}:{failed.Groups["name"].Value}" : null, total);
            }
        }

        return new MutantRunResult(MutantStatus.Survived, null, total);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>
    /// A hash of the names and text of the package's <c>_test.go</c> files, or null when they cannot be read
    /// (the mutant then runs again).
    /// </summary>
    internal static string? Fingerprint(string packageDirectory)
    {
        try
        {
            var text = new System.Text.StringBuilder();
            foreach (string file in Directory.GetFiles(packageDirectory, "*_test.go").Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal))
            {
                text.Append(file).Append('\0').Append(File.ReadAllText(Path.Combine(packageDirectory, file)).ReplaceLineEndings("\n")).Append('\0');
            }

            return ResultCache.HashText(text.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private Task<ProcessResult> RunAsync(GoTestBinary binary, IEnumerable<string> arguments, int? mutant, string? coverage, TimeSpan timeout, CancellationToken cancellationToken, int hitLimit = 0)
    {
        Interlocked.Increment(ref _processes);
        Dictionary<string, string?> environment = _options.Engine.ProcessEnvironment();
        environment["MUTATE_ACTIVE"] = mutant?.ToString(CultureInfo.InvariantCulture);
        environment["MUTATE_COVERAGE"] = coverage;
        environment["MUTATE_HIT_LIMIT"] = hitLimit > 0 ? hitLimit.ToString(CultureInfo.InvariantCulture) : null;
        return ProcessRunner.RunAsync(binary.Path, arguments, binary.Directory, environment, timeout, cancellationToken);
    }

    [GeneratedRegex(@"^\s*--- FAIL: (?<name>[^\s/]+)", RegexOptions.Multiline)]
    private static partial Regex FailLine();
}

/// <summary>The tests could not be listed or run at all, with no mutant active.</summary>
public sealed class GoRunFailedException(string message) : Exception(message);

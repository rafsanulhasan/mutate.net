using System.Globalization;
using System.Text.RegularExpressions;
using MutateNet.Core;

namespace MutateNet.Rust;

/// <summary>Settings for <see cref="RustTestRunner"/>.</summary>
public sealed class RustTestRunnerOptions
{
    /// <summary>The test binaries cargo built, every mutant in place.</summary>
    public required IReadOnlyList<TestBinary> Binaries { get; init; }

    /// <summary>The package folder (the copy); tests run there, as <c>cargo test</c> runs them.</summary>
    public required string PackageDirectory { get; init; }

    /// <summary>Where the coverage pass writes the mutants each test reaches.</summary>
    public required string CoverageDirectory { get; init; }

    /// <summary>The limit for the coverage pass.</summary>
    public TimeSpan CoverageTimeout { get; init; } = TimeSpan.FromMinutes(10);
}

/// <summary>
/// Runs a Rust package's tests against mutants. The test binaries hold every mutant; <c>MUTATE_ACTIVE</c> picks one,
/// so each run is a fresh process of an already built binary, with only the tests that reach the mutant selected
/// by name. The coverage pass learns which tests reach which mutants from the name of the thread that reached it:
/// libtest runs each test on a thread named after the test.
/// </summary>
public sealed partial class RustTestRunner : ITestRunner
{
    private readonly RustTestRunnerOptions _options;
    private readonly Dictionary<string, (int Binary, string Name)> _tests = new(StringComparer.Ordinal);

    /// <summary>Creates a runner.</summary>
    public RustTestRunner(RustTestRunnerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <summary>Test processes started so far.</summary>
    public int ProcessesStarted => _processes;

    private int _processes;

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        var tests = new List<TestCoverage>();
        var staticHits = new Dictionary<int, long>();
        for (int b = 0; b < _options.Binaries.Count; b++)
        {
            TestBinary binary = _options.Binaries[b];
            ProcessResult list = await RunAsync(binary, ["--list", "--format", "terse"], null, null, _options.CoverageTimeout, cancellationToken).ConfigureAwait(false);
            if (list.ExitCode != 0)
            {
                throw new RustRunFailedException($"{binary.DisplayName}: could not list its tests: {list.Error.Trim()}");
            }

            string[] names = [.. list.Output.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.EndsWith(": test", StringComparison.Ordinal)).Select(l => l[..^": test".Length])];
            if (names.Length == 0)
            {
                continue;
            }

            string coverage = Path.Combine(_options.CoverageDirectory, b.ToString(CultureInfo.InvariantCulture));
            if (Directory.Exists(coverage))
            {
                Directory.Delete(coverage, recursive: true);
            }

            Directory.CreateDirectory(coverage);
            ProcessResult run = await RunAsync(binary, [], null, coverage, _options.CoverageTimeout, cancellationToken).ConfigureAwait(false);
            if (run.TimedOut)
            {
                throw new RustRunFailedException($"{binary.DisplayName}: the tests did not finish within {_options.CoverageTimeout.TotalMinutes} minutes.");
            }

            Dictionary<string, string> outcomes = Outcomes(run.Output);
            var known = new HashSet<string>(names, StringComparer.Ordinal);
            // The last line of each thread and mutant holds the thread's count (a line per power of two and one when
            // the thread ends): keep the highest, then add up the threads.
            var counts = new Dictionary<(string Thread, string Serial, int Id), long>();
            foreach (string file in Directory.EnumerateFiles(coverage, "*.txt"))
            {
                foreach (string line in await File.ReadAllLinesAsync(file, cancellationToken).ConfigureAwait(false))
                {
                    if (ParseCoverageLine(line) is { } entry)
                    {
                        var key = (entry.Thread, entry.Serial, entry.Id);
                        counts[key] = Math.Max(counts.GetValueOrDefault(key), entry.Count);
                    }
                }
            }

            var hits = new Dictionary<string, Dictionary<int, long>>(StringComparer.Ordinal);
            foreach (((string thread, _, int id), long count) in counts)
            {
                // Reached outside a test's own thread: every test must run against it.
                Dictionary<int, long> into = known.Contains(thread)
                    ? hits.TryGetValue(thread, out Dictionary<int, long>? set) ? set : hits[thread] = []
                    : staticHits;
                into[id] = into.GetValueOrDefault(id) + count;
            }

            TimeSpan each = run.Elapsed / names.Length;
            foreach (string name in names)
            {
                string id = $"{b}:{name}";
                _tests[id] = (b, name);
                bool passed = outcomes.TryGetValue(name, out string? outcome) ? outcome is "ok" or "ignored" : run.ExitCode == 0;
                Dictionary<int, long> reached = hits.GetValueOrDefault(name) ?? [];
                tests.Add(new TestCoverage(id, $"{binary.DisplayName} > {name}", passed, each, [.. reached.Keys], HitCounts: [.. reached.Values.Select(Clamp)]));
            }
        }

        return new CoverageResult(tests, [.. staticHits.Keys], [.. staticHits.Values.Select(Clamp)]);
    }

    /// <summary>The exit code of a test process that the runtime switch ended at the hit limit.</summary>
    internal const int HitLimitExitCode = 86;

    /// <summary>A coverage line: thread name, thread serial, mutant id and the thread's count so far, tab-separated.</summary>
    internal static (string Thread, string Serial, int Id, long Count)? ParseCoverageLine(string line)
    {
        int countTab = line.LastIndexOf('\t');
        int idTab = countTab > 0 ? line.LastIndexOf('\t', countTab - 1) : -1;
        int serialTab = idTab > 0 ? line.LastIndexOf('\t', idTab - 1) : -1;
        if (serialTab < 0
            || !int.TryParse(line.AsSpan(idTab + 1, countTab - idTab - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)
            || !long.TryParse(line.AsSpan(countTab + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out long count))
        {
            return null;
        }

        return (line[..serialTab], line[(serialTab + 1)..idTab], id, count);
    }

    private static int Clamp(long count) => (int)Math.Min(count, int.MaxValue);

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
            string[] names = [.. group];
            // A long list of names would pass the command-line limit; then the whole binary runs.
            string[] filter = names.Sum(n => n.Length + 3) < 16_000 ? ["--exact", .. names] : [];
            TimeSpan left = timeout - total;
            if (left <= TimeSpan.Zero)
            {
                return new MutantRunResult(MutantStatus.Timeout, null, total);
            }

            ProcessResult run = await RunAsync(_options.Binaries[group.Key], filter, mutantId, null, left, cancellationToken, hitLimit).ConfigureAwait(false);
            total += run.Elapsed;
            if (run.TimedOut)
            {
                return new MutantRunResult(MutantStatus.Timeout, null, timeout);
            }

            if (hitLimit > 0 && run.ExitCode == HitLimitExitCode && run.Error.Contains("mutate.net: hit limit reached", StringComparison.Ordinal))
            {
                return new MutantRunResult(MutantStatus.HitLimit, null, total, MutantRunResult.HitLimitReason(hitLimit));
            }

            if (run.ExitCode != 0)
            {
                string? failed = Outcomes(run.Output).FirstOrDefault(o => o.Value == "FAILED").Key;
                return new MutantRunResult(MutantStatus.Killed, failed is null ? null : $"{group.Key}:{failed}", total);
            }
        }

        return new MutantRunResult(MutantStatus.Survived, null, total);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>Each test's outcome (<c>ok</c>, <c>FAILED</c>, <c>ignored</c>) from libtest's output.</summary>
    internal static Dictionary<string, string> Outcomes(string output)
    {
        var outcomes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in TestLine().Matches(output))
        {
            outcomes[match.Groups["name"].Value] = match.Groups["outcome"].Value;
        }

        return outcomes;
    }

    private Task<ProcessResult> RunAsync(TestBinary binary, IEnumerable<string> arguments, int? mutant, string? coverage, TimeSpan timeout, CancellationToken cancellationToken, int hitLimit = 0)
    {
        Interlocked.Increment(ref _processes);
        var environment = new Dictionary<string, string?>
        {
            ["MUTATE_ACTIVE"] = mutant?.ToString(CultureInfo.InvariantCulture),
            ["MUTATE_COVERAGE"] = coverage,
            ["MUTATE_HIT_LIMIT"] = hitLimit > 0 ? hitLimit.ToString(CultureInfo.InvariantCulture) : null,
            ["CARGO_MANIFEST_DIR"] = _options.PackageDirectory,
            ["RUST_BACKTRACE"] = "0",
        };
        return ProcessRunner.RunAsync(binary.Path, arguments, _options.PackageDirectory, environment, timeout, cancellationToken);
    }

    [GeneratedRegex(@"^test (?<name>.+?) \.\.\. (?<outcome>ok|FAILED|ignored)", RegexOptions.Multiline)]
    private static partial Regex TestLine();
}

/// <summary>The tests could not be listed or run at all, with no mutant active.</summary>
public sealed class RustRunFailedException(string message) : Exception(message);

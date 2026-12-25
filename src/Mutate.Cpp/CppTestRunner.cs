using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Cpp;

/// <summary>Settings for <see cref="CppTestRunner"/>.</summary>
public sealed class CppTestRunnerOptions
{
    /// <summary>What the build left.</summary>
    public required CppTestSetup Setup { get; init; }

    /// <summary>A folder for the coverage files.</summary>
    public required string CoverageDirectory { get; init; }

    /// <summary>Which tests to run; null for all. A test's CTest labels are its categories.</summary>
    public TestFilter? TestFilter { get; init; }

    /// <summary>How many test programs run at a time in the coverage pass.</summary>
    public int Concurrency { get; init; } = System.Environment.ProcessorCount;

    /// <summary>The limit for one test in the coverage pass.</summary>
    public TimeSpan CoverageTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>More environment variables for the tests.</summary>
    internal IReadOnlyDictionary<string, string?> Environment { get; init; } = new Dictionary<string, string?>();
}

/// <summary>
/// Runs a CMake project's tests against mutants, by starting their programs as CTest does. The coverage pass runs each
/// test once in its own process and records the mutants it reaches. A mutant then runs the tests that reach it, until one
/// fails. Tests of one GoogleTest program run in one process where they also pass together without a mutant; a program
/// CTest knows as a single test is split into its GoogleTest tests.
/// </summary>
public sealed partial class CppTestRunner : ITestRunner
{
    // The exit code of a test program that the switch ended at the hit limit.
    private const int HitLimitExitCode = 86;
    private const string FilterArgument = "--gtest_filter=";

    // Command lines have a limit (32,767 characters on Windows).
    private const int MaxFilterLength = 20_000;

    private readonly CppTestRunnerOptions _options;
    private readonly Dictionary<string, TestProgram> _tests = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _programs = new(StringComparer.Ordinal);
    private int _processes;

    /// <summary>Creates a runner.</summary>
    public CppTestRunner(CppTestRunnerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <summary>Test processes started so far.</summary>
    public int ProcessesStarted => _processes;

    /// <summary>One test: how it runs, and for a GoogleTest test its filter and the program run it can share.</summary>
    private sealed record TestProgram(CTest Test, string? Filter, string? Group);

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        await OffContext.Leave();
        List<(string Id, TestProgram Program)> tests = await SelectAsync(cancellationToken);
        if (Directory.Exists(_options.CoverageDirectory))
        {
            Directory.Delete(_options.CoverageDirectory, recursive: true);
        }

        Directory.CreateDirectory(_options.CoverageDirectory);
        using var gate = new SemaphoreSlim(_options.Concurrency);
        TestCoverage[] covered = await Task.WhenAll(tests.Select((t, i) => GatedAsync(gate, async () =>
        {
            string file = Path.Combine(_options.CoverageDirectory, $"{i}.txt");
            ProcessResult run = await RunAsync(t.Program.Test, t.Program.Filter, null, file, _options.CoverageTimeout, cancellationToken);
            Dictionary<int, int> hits = File.Exists(file) ? ReadCoverage(await File.ReadAllLinesAsync(file, cancellationToken)) : [];
            return new TestCoverage(
                t.Id,
                t.Id,
                !run.TimedOut && t.Program.Test.Passed(run.ExitCode, run.Output + run.Error),
                run.Elapsed,
                [.. hits.Keys],
                _options.Setup.Fingerprint,
                HitCounts: [.. hits.Values]);
        }, cancellationToken)));

        // Tests that fail once they share a process would seem to kill every mutant.
        TestProgram[][] groups = [.. tests.Select(t => t.Program).Where(p => p.Group is not null).GroupBy(p => p.Group, StringComparer.Ordinal).Select(g => g.ToArray()).Where(g => g.Length > 1)];
        string?[] shared = await Task.WhenAll(groups.Select(g => GatedAsync(gate, async () =>
        {
            foreach (string filter in Filters(g.Select(p => p.Filter!)))
            {
                ProcessResult run = await RunAsync(g[0].Test, filter, null, null, _options.CoverageTimeout, cancellationToken);
                if (run.TimedOut || run.ExitCode != 0)
                {
                    return null;
                }
            }

            return g[0].Group;
        }, cancellationToken)));
        foreach ((string id, TestProgram program) in tests)
        {
            _tests[id] = shared.Contains(program.Group) ? program : program with { Group = null };
        }

        return new CoverageResult(covered, []);
    }

    /// <summary>Runs the selected tests once, without a mutant and in as few processes as they allow.</summary>
    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        await OffContext.Leave();
        List<(string Id, TestProgram Program)> tests = await SelectAsync(cancellationToken);
        using var gate = new SemaphoreSlim(_options.Concurrency);
        await Task.WhenAll(tests.GroupBy(t => Process(t.Id, t.Program), t => t.Program).Select(g => g.ToArray()).SelectMany(g =>
            (g[0].Filter is null ? (IEnumerable<string?>)[null] : Filters(g.Select(p => p.Filter!))).Select(filter => GatedAsync(gate, async () =>
            {
                ProcessResult run = await RunAsync(g[0].Test, filter, null, null, _options.CoverageTimeout, cancellationToken);
                if (filter is not null && g.Length > 1 && (run.TimedOut || run.ExitCode is not (0 or 1)))
                {
                    // A crash takes the counts of the other tests with it.
                    foreach (TestProgram alone in g)
                    {
                        await RunAsync(alone.Test, alone.Filter, null, null, _options.CoverageTimeout, cancellationToken);
                    }
                }

                return run;
            }, cancellationToken))));
    }

    /// <summary>What tests that run in one process have in common: their program, or for a test on its own its name.</summary>
    private static (string? Group, string? Alone) Process(string id, TestProgram program) => (program.Group, program.Group is null ? id : null);

    private async Task<List<(string Id, TestProgram Program)>> SelectAsync(CancellationToken cancellationToken)
    {
        var tests = new List<(string Id, TestProgram Program)>();
        foreach (CTest test in _options.Setup.Tests)
        {
            tests.AddRange((await SplitAsync(test, cancellationToken)).Select(p => (p.Filter is null || p.Test.Name.EndsWith(p.Filter, StringComparison.Ordinal) ? p.Test.Name : $"{p.Test.Name} > {p.Filter}", p)));
        }

        if (_options.TestFilter is { } selected)
        {
            int found = tests.Count;
            tests.RemoveAll(t => !selected.Matches(new TestInfo(t.Program.Filter ?? t.Id, t.Id, [.. t.Program.Test.Labels.Select(l => new KeyValuePair<string, string>("Category", l))])));
            if (tests.Count == 0)
            {
                throw new NoTestsSelectedException(found);
            }
        }

        return tests;
    }

    private static async Task<T> GatedAsync<T>(SemaphoreSlim gate, Func<Task<T>> run, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await run();
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>The GoogleTest tests a CTest test runs; the test itself when it is not a GoogleTest program.</summary>
    private async Task<IReadOnlyList<TestProgram>> SplitAsync(CTest test, CancellationToken cancellationToken)
    {
        if (!test.IsPlain || !_programs.GetOrAdd(test.Command[0], GoogleTestKind).StartsWith("gtest", StringComparison.Ordinal))
        {
            return [new TestProgram(test, null, null)];
        }

        // GoogleTest takes the last filter it is given.
        string? given = test.Command.LastOrDefault(a => a.StartsWith(FilterArgument, StringComparison.Ordinal))?[FilterArgument.Length..];
        CTest plain = test with { Command = [.. test.Command.Where(a => !a.StartsWith(FilterArgument, StringComparison.Ordinal))] };
        string group = string.Join('\0', [.. plain.Command, plain.Directory, .. plain.Environment.Select(e => $"{e.Key}={e.Value}")]);
        if (given is not null && !given.AsSpan().ContainsAny("*?:-"))
        {
            return [new TestProgram(plain, given, group)];
        }

        ProcessResult list = await RunAsync(
            plain with { Command = [.. plain.Command, "--gtest_list_tests"] }, given, null, null, _options.CoverageTimeout, cancellationToken);
        string[] names = list.ExitCode == 0 ? [.. ReadTestList(list.Output)] : [];
        return names.Length == 0 ? [new TestProgram(test, null, null)] : [.. names.Select(n => new TestProgram(plain, n, group))];
    }

    /// <summary><c>gtest</c> for a GoogleTest program, <c>gtest-fast</c> when it can stop at the first failure, else empty.</summary>
    internal static string GoogleTestKind(string program)
    {
        if (!File.Exists(program))
        {
            return "";
        }

        ReadOnlySpan<byte> bytes = File.ReadAllBytes(program);
        return bytes.IndexOf("gtest_list_tests"u8) >= 0 || bytes.IndexOf("list_tests"u8) >= 0 && bytes.IndexOf("GTEST_"u8) >= 0
            ? bytes.IndexOf("fail_fast"u8) >= 0 ? "gtest-fast" : "gtest"
            : "";
    }

    /// <summary>Reads what <c>--gtest_list_tests</c> writes: a line <c>Suite.</c>, then its tests, indented.</summary>
    internal static IEnumerable<string> ReadTestList(string output)
    {
        string suite = "";
        foreach (string line in output.Split('\n'))
        {
            string name = line.Split("  #")[0].TrimEnd();
            if (name.StartsWith("  ", StringComparison.Ordinal) && suite.Length > 0)
            {
                string test = suite + name.Trim();
                if (!test.Contains("DISABLED_", StringComparison.Ordinal))
                {
                    yield return test;
                }
            }
            else
            {
                suite = name.EndsWith('.') && !name.Contains(' ') ? name : "";
            }
        }
    }

    /// <summary>Joins test names to GoogleTest filters no longer than a command line can take.</summary>
    private static IEnumerable<string> Filters(IEnumerable<string> names)
    {
        var filter = new StringBuilder();
        foreach (string name in names)
        {
            if (filter.Length > 0 && filter.Length + name.Length > MaxFilterLength)
            {
                yield return filter.ToString();
                filter.Clear();
            }

            filter.Append(filter.Length > 0 ? ":" : "").Append(name);
        }

        yield return filter.ToString();
    }

    /// <summary>Reads a coverage file: lines <c>id count</c>, each time a mutant's count reaches a power of two.</summary>
    internal static Dictionary<int, int> ReadCoverage(IEnumerable<string> lines)
    {
        var counts = new Dictionary<int, int>();
        foreach (string[] parts in lines.Select(l => l.Split(' ')))
        {
            // Threads can write into each other's lines.
            if (parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int id) && uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint count))
            {
                counts[id] = Math.Max(counts.GetValueOrDefault(id), (int)Math.Min(count, int.MaxValue));
            }
        }

        return counts;
    }

    /// <inheritdoc />
    /// <remarks>Every run is a fresh process, so <paramref name="freshHost"/> changes nothing.</remarks>
    public Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken) =>
        RunMutantAsync(mutantId, testIds, timeout, freshHost, hitLimit: 0, cancellationToken);

    /// <inheritdoc />
    /// <remarks>Every run is a fresh process, so <paramref name="freshHost"/> changes nothing.</remarks>
    public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, int hitLimit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        long start = Stopwatch.GetTimestamp();
        foreach ((CTest test, string? filter, string[] ids) in Runs(testIds))
        {
            TimeSpan left = timeout - Stopwatch.GetElapsedTime(start);
            if (left <= TimeSpan.Zero)
            {
                return new MutantRunResult(MutantStatus.Timeout, null, timeout);
            }

            ProcessResult run = await RunAsync(test, filter, mutantId, null, left, cancellationToken, hitLimit).ConfigureAwait(false);
            if (run.TimedOut)
            {
                return new MutantRunResult(MutantStatus.Timeout, null, timeout);
            }

            TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
            string output = run.Output + run.Error;
            if (hitLimit > 0 && run.ExitCode == HitLimitExitCode && output.Contains("mutate.net: hit limit reached", StringComparison.Ordinal))
            {
                return new MutantRunResult(MutantStatus.HitLimit, null, elapsed, MutantRunResult.HitLimitReason(hitLimit));
            }

            if (!test.Passed(run.ExitCode, output))
            {
                string? killer = ids.Length == 1 ? ids[0]
                    : LastStarted().Matches(run.Output).LastOrDefault(m => !run.Output.Contains($"[       OK ] {m.Groups["name"].Value} ", StringComparison.Ordinal)) is { } last
                        ? ids.FirstOrDefault(id => _tests[id].Filter == last.Groups["name"].Value)
                        : null;
                return new MutantRunResult(MutantStatus.Killed, killer, elapsed);
            }
        }

        return new MutantRunResult(MutantStatus.Survived, null, Stopwatch.GetElapsedTime(start));
    }

    /// <summary>The processes that run some tests, in the order of the first test of each.</summary>
    private IEnumerable<(CTest Test, string? Filter, string[] Ids)> Runs(IReadOnlyList<string> testIds)
    {
        foreach (IGrouping<(string?, string?), string> group in testIds.GroupBy(id => Process(id, _tests[id])))
        {
            string[] ids = [.. group];
            TestProgram program = _tests[ids[0]];
            if (ids.Length == 1)
            {
                yield return (program.Test, program.Filter, ids);
                continue;
            }

            CTest test = _programs[program.Test.Command[0]] == "gtest-fast" ? program.Test with { Command = [.. program.Test.Command, "--gtest_fail_fast"] } : program.Test;
            foreach (string filter in Filters(ids.Select(id => _tests[id].Filter!)))
            {
                yield return (test, filter, ids);
            }
        }
    }

    private Task<ProcessResult> RunAsync(CTest test, string? filter, int? mutant, string? coverage, TimeSpan timeout, CancellationToken cancellationToken, int hitLimit = 0)
    {
        Interlocked.Increment(ref _processes);
        var environment = new Dictionary<string, string?>(test.Environment)
        {
            ["MUTATE_ACTIVE"] = mutant?.ToString(CultureInfo.InvariantCulture),
            ["MUTATE_COVERAGE"] = coverage,
            ["MUTATE_COUNT"] = coverage is null ? null : _options.Setup.MutantCount.ToString(CultureInfo.InvariantCulture),
            ["MUTATE_HIT_LIMIT"] = hitLimit > 0 ? hitLimit.ToString(CultureInfo.InvariantCulture) : null,
        };
        foreach ((string name, string? value) in _options.Environment)
        {
            environment[name] = value;
        }

        IEnumerable<string> arguments = filter is null ? test.Command.Skip(1) : [.. test.Command.Skip(1), FilterArgument + filter];
        return ProcessRunner.RunAsync(test.Command[0], arguments, test.Directory, environment, timeout, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    // A test that crashed has no line saying so, so the killer is the last test that began and did not pass.
    [GeneratedRegex(@"^\[ RUN      \] (?<name>\S+)", RegexOptions.Multiline)]
    private static partial Regex LastStarted();
}

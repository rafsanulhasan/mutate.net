using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Java;

/// <summary>Settings for <see cref="JavaTestRunner"/>.</summary>
public sealed class JavaTestRunnerOptions
{
    /// <summary>The engine (for Java).</summary>
    public required JavaEngine Engine { get; init; }

    /// <summary>What the build left.</summary>
    public required JavaTestSetup Setup { get; init; }

    /// <summary>A folder for the runner's files.</summary>
    public required string WorkDirectory { get; init; }

    /// <summary>Which tests to run; null for all. A test's tags are its categories.</summary>
    public TestFilter? TestFilter { get; init; }

    /// <summary>The limit for the coverage pass and for the start of a JVM.</summary>
    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromMinutes(30);
}

/// <summary>
/// Runs a Java project's tests on the JUnit Platform against mutants. The coverage pass runs the whole suite twice in
/// one JVM and records the mutants each test method reaches. Mutants then run in warm JVMs, one after another. Code that
/// runs once per process (static initializers, and what only the first of the two runs reached) gets a new JVM per mutant,
/// and a JVM that runs past the time limit is stopped and replaced.
/// </summary>
public sealed class JavaTestRunner : ITestRunner
{
    private readonly JavaTestRunnerOptions _options;
    private readonly string _testList;
    private readonly ConcurrentBag<TestWorker> _idle = [];
    private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
    private string[] _tests = [];

    /// <summary>Creates a runner.</summary>
    public JavaTestRunner(JavaTestRunnerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _testList = Path.Combine(options.WorkDirectory, "tests.txt");
    }

    private IEnumerable<string> Arguments(params IEnumerable<string> mode) =>
    [
        // Many short runs side by side: quick to start and small matters more than the last bit of speed.
        "-XX:+UseSerialGC",
        "-XX:TieredStopAtLevel=1",
        "-ea",
        $"-Dbasedir={_options.Setup.Directory}",
        .. _options.Setup.Preview ? (string[])["--enable-preview"] : [],
        "@" + ClasspathFile(),
        "MutateRunner",
        .. mode,
    ];

    /// <summary>The classpath in a file, since it can be too long for a command line.</summary>
    private string ClasspathFile()
    {
        string path = Path.Combine(_options.WorkDirectory, "classpath.args");
        if (!File.Exists(path))
        {
            WriteClasspath(path, _options.Setup.Classpath);
        }

        return path;
    }

    /// <summary>Writes a file that java reads with <c>@file</c>.</summary>
    internal static void WriteClasspath(string path, IEnumerable<string> classpath)
    {
        string text = string.Join(Path.PathSeparator, classpath).Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        File.WriteAllText(path, $"-cp\n\"{text}\"\n");
    }

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_options.WorkDirectory);
        File.Delete(Path.Combine(_options.WorkDirectory, "classpath.args"));
        string result = Path.Combine(_options.WorkDirectory, "coverage.txt");
        File.Delete(result);
        JavaTestSetup setup = _options.Setup;
        ProcessResult run = await ProcessRunner.RunAsync(
            _options.Engine.JavaPath,
            Arguments(["coverage", result, setup.MutantCount.ToString(CultureInfo.InvariantCulture), setup.TestClassPattern, .. setup.TestClasses.Where(Directory.Exists)]),
            setup.Directory,
            null,
            _options.StartTimeout,
            cancellationToken).ConfigureAwait(false);
        if (!File.Exists(result))
        {
            throw new TreeRunFailedException(run.TimedOut
                ? $"The tests did not finish within {_options.StartTimeout.TotalMinutes:0} minutes."
                : $"The JUnit Platform could not run the tests (exit code {run.ExitCode}): {TreeBuild.Tail(run.Output + run.Error)}");
        }

        ILookup<string, string[]> lines = (await File.ReadAllLinesAsync(result, cancellationToken).ConfigureAwait(false))
            .Select(l => l.Split('\t'))
            .ToLookup(l => l[0], l => l[1..], StringComparer.Ordinal);
        if (lines["broken"].Any())
        {
            throw new TreeRunFailedException($"Tests fail without a mutant, outside any test method. {string.Join(Environment.NewLine, lines["broken"].Select(b => b[0]).Take(10))}");
        }

        var tests = new List<TestCoverage>();
        foreach (string[] test in lines["test"])
        {
            if (_options.TestFilter is { } filter && !filter.Matches(InfoOf(test[1], test[2], test[7])))
            {
                continue;
            }

            string? source = SourceOf(test[2]);
            Dictionary<int, int> hits = Hits(test[6]);
            tests.Add(new TestCoverage(
                test[0],
                test[1],
                bool.Parse(test[3]),
                TimeSpan.FromSeconds(double.Parse(test[5], CultureInfo.InvariantCulture)),
                [.. hits.Keys],
                source is null ? null : ResultCache.HashText(await File.ReadAllTextAsync(source, cancellationToken).ConfigureAwait(false)),
                source,
                [.. hits.Values])
            {
                Repeatable = bool.Parse(test[4]),
            });
        }

        if (_options.TestFilter is not null && tests.Count == 0)
        {
            throw new NoTestsSelectedException(lines["test"].Count());
        }

        _tests = [.. tests.Select(t => t.TestId)];
        for (int i = 0; i < _tests.Length; i++)
        {
            _numbers[_tests[i]] = i;
        }

        await File.WriteAllLinesAsync(_testList, _tests, cancellationToken).ConfigureAwait(false);
        Dictionary<int, int> statics = Hits(lines["static"].First()[0]);
        return new CoverageResult(tests, [.. statics.Keys], [.. statics.Values])
        {
            ProcessStateMutantIds = [.. lines["state"].First()[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(i => int.Parse(i, CultureInfo.InvariantCulture))],
        };
    }

    /// <summary>What a test filter sees of a test.</summary>
    internal static TestInfo InfoOf(string name, string className, string tags) => new(
        name.Split('(')[0],
        name,
        [.. tags.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => new KeyValuePair<string, string>("Category", t))],
        className);

    /// <summary>Reads <c>id:count id:count</c>.</summary>
    internal static Dictionary<int, int> Hits(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(h => h.Split(':'))
            .ToDictionary(h => int.Parse(h[0], CultureInfo.InvariantCulture), h => int.Parse(h[1], CultureInfo.InvariantCulture));

    /// <summary>The file that declares a test class (a nested class is in the file of its outermost one), or null.</summary>
    private string? SourceOf(string className)
    {
        string path = className.Split('$')[0].Replace('.', Path.DirectorySeparatorChar);
        return _options.Setup.TestSources
            .SelectMany(s => (string[])[Path.Combine(s, path + ".java"), Path.Combine(s, path + ".kt"), Path.Combine(s, path + ".groovy")])
            .FirstOrDefault(File.Exists);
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

        TestWorker worker = !freshHost && _idle.TryTake(out TestWorker? idle) ? idle : await StartWorkerAsync(cancellationToken).ConfigureAwait(false);
        string request = string.Create(CultureInfo.InvariantCulture, $"{mutantId} {hitLimit} {string.Join(',', testIds.Select(t => _numbers[t]))}");
        long start = Stopwatch.GetTimestamp();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        string? answer = null;
        bool timedOut = false;
        try
        {
            answer = await worker.SendAsync(request, limit.Token).ConfigureAwait(false) ? await worker.ReadAsync(limit.Token).ConfigureAwait(false) : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            timedOut = true;
        }
        finally
        {
            if (answer is null || freshHost)
            {
                await worker.StopAsync().ConfigureAwait(false);
            }
            else
            {
                _idle.Add(worker);
            }
        }

        TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
        if (timedOut)
        {
            return new MutantRunResult(MutantStatus.Timeout, null, timeout);
        }

        return answer switch
        {
            "survived" => new MutantRunResult(MutantStatus.Survived, null, elapsed),
            "hit-limit" => new MutantRunResult(MutantStatus.HitLimit, null, elapsed, MutantRunResult.HitLimitReason(hitLimit)),
            // The mutant ended the JVM.
            null => new MutantRunResult(MutantStatus.Killed, null, elapsed),
            _ => new MutantRunResult(MutantStatus.Killed, int.Parse(answer["killed ".Length..], CultureInfo.InvariantCulture) is >= 0 and int test ? _tests[test] : null, elapsed),
        };
    }

    private async Task<TestWorker> StartWorkerAsync(CancellationToken cancellationToken)
    {
        TestWorker worker = TestWorker.Start(_options.Engine.JavaPath, Arguments("serve", _testList), _options.Setup.Directory, new Dictionary<string, string?>());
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
            throw new TreeRunFailedException($"A JVM for the tests did not start: {TreeBuild.Tail(worker.Log)}");
        }

        return worker;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        while (_idle.TryTake(out TestWorker? worker))
        {
            await worker.StopAsync().ConfigureAwait(false);
        }
    }
}

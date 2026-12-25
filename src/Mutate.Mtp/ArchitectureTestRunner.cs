using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using MutateNet.Core;

namespace MutateNet.Mtp;

/// <summary>Settings for <see cref="ArchitectureTestRunner"/>.</summary>
public sealed class ArchitectureTestRunnerOptions
{
    /// <summary>The built test application (the test project's output .dll), outside the sandbox.</summary>
    public required string TestApplicationPath { get; init; }

    /// <summary>The architecture mutants of each mutated project; those whose assembly the test output lacks are left out.</summary>
    public required IReadOnlyList<IAssemblyVariants> Variants { get; init; }

    /// <summary>Picks the architecture tests.</summary>
    public required Func<DiscoveredTest, bool> IsArchitectureTest { get; init; }

    /// <summary>A directory the runner may delete and fill.</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>The most test processes at once, each with a copy of the test output of its own.</summary>
    public int Concurrency { get; init; } = Math.Max(1, Environment.ProcessorCount / 2);

    /// <summary>Computes a fingerprint of a test's source for the result cache; null leaves tests without one.</summary>
    public Func<DiscoveredTest, string?>? Fingerprint { get; init; }

    /// <summary>The run's test filter: an architecture test it leaves out does not run.</summary>
    public TestFilter? TestFilter { get; init; }

    /// <summary>The test project's .runsettings file, as for <see cref="MtpTestRunnerOptions.RunSettings"/>.</summary>
    public RunSettings? RunSettings { get; init; }

    /// <summary>The limit for the tests on the original assembly.</summary>
    public TimeSpan BaselineTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Leaves <see cref="WorkingDirectory"/> in place on dispose, to look into a run.</summary>
    public bool KeepWorkingDirectory { get; init; }

    /// <summary>Records host start-ups; null records nothing.</summary>
    public RunTimings? Timings { get; init; }
}

/// <summary>
/// Runs a test project's architecture tests. They read assemblies from disk, and often keep what they read for the life
/// of the process, so the run-time switch means nothing to them: each mutant is a copy of the original assembly with
/// one change (<see cref="IAssemblyVariants"/>), put into a sandbox before a fresh test process starts there. All
/// architecture tests cover all of these mutants; other mutants never fail here, since the code they change does not run.
/// </summary>
public sealed class ArchitectureTestRunner : ITestRunner
{
    // What a rule never throws, but reading a changed assembly might: such a failure says nothing about the rule.
    private static readonly string[] s_loadFailures =
        ["TypeLoadException", "BadImageFormatException", "MissingMethodException", "MissingFieldException", "TypeAccessException", "MethodAccessException", "FileLoadException", "InvalidProgramException"];

    private readonly ArchitectureTestRunnerOptions _options;
    private readonly ITestPlatforms _platforms;
    private readonly Dictionary<int, IAssemblyVariants> _variants;
    private readonly string _outputDirectory;
    private readonly Channel<Slot> _idle = Channel.CreateUnbounded<Slot>();
    private int _slots;
    private Dictionary<string, string> _keys = new(StringComparer.Ordinal);

    /// <summary>Creates a runner. Nothing starts until the first call.</summary>
    public ArchitectureTestRunner(ArchitectureTestRunnerOptions options)
        : this(options, new TestPlatforms())
    {
    }

    internal ArchitectureTestRunner(ArchitectureTestRunnerOptions options, ITestPlatforms platforms)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _platforms = platforms;
        _outputDirectory = Path.GetDirectoryName(Path.GetFullPath(options.TestApplicationPath))!;
        _variants = options.Variants
            .Where(v => File.Exists(Path.Combine(_outputDirectory, v.AssemblyFileName)))
            .SelectMany(v => v.MutantIds.Select(id => (Id: id, Variants: v)))
            .ToDictionary(v => v.Id, v => v.Variants);
    }

    /// <summary>
    /// A sandbox that one test process at a time runs from. Test ids can depend on the assembly's path (xUnit's do), so
    /// each sandbox knows its own id for each test.
    /// </summary>
    private sealed class Slot(string directory)
    {
        public string Directory { get; } = directory;

        public string? Application { get; set; }

        public bool VsTest { get; set; }

        public int Hosts { get; set; }

        public ConcurrentDictionary<string, JsonElement> VsTestCases { get; } = new(StringComparer.Ordinal);

        /// <summary>The id here of each test, by <see cref="Keys"/>; null before the first discovery.</summary>
        public Dictionary<string, string>? Ids { get; set; }
    }

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        if (_variants.Count == 0)
        {
            return new CoverageResult([], []);
        }

        Slot slot = await RentAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            TestHost host = await StartHostAsync(slot, cancellationToken).ConfigureAwait(false);
            await using (host.ConfigureAwait(false))
            {
                IReadOnlyList<DiscoveredTest> discovered = await host.DiscoverAsync(cancellationToken).ConfigureAwait(false);
                slot.Ids = Keys(discovered);
                _keys = slot.Ids.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);
                DiscoveredTest[] selected = [.. discovered
                    .Where(t => _options.IsArchitectureTest(t) && (_options.TestFilter is not { } filter || filter.Matches(t.ToTestInfo())))
                    .OrderBy(t => t.FullyQualifiedName, StringComparer.Ordinal).ThenBy(t => t.Id, StringComparer.Ordinal)];
                if (selected.Length == 0)
                {
                    return new CoverageResult([], []);
                }

                HostRunResult run = await host.RunAsync([.. selected.Select(t => t.Id)], stopAtFirstFailure: false, _options.BaselineTimeout, cancellationToken).ConfigureAwait(false);
                Dictionary<string, TestResult> results = run.Tests.ToDictionary(t => t.Id, StringComparer.Ordinal);
                int[] ids = [.. _variants.Keys.Order()];
                return new CoverageResult([.. selected.Select(t =>
                {
                    TestResult? result = results.GetValueOrDefault(t.Id);
                    bool passed = result is { Outcome: TestOutcome.Passed or TestOutcome.Skipped };
                    // Not repeatable: every run needs a process of its own, so a mutant's tests must not be split into stages.
                    return new TestCoverage(t.Id, t.ReportName, passed, result?.Duration ?? TimeSpan.Zero, ids, Fingerprint(t), t.FilePath) { Repeatable = false };
                })], []);
            }
        }
        finally
        {
            _idle.Writer.TryWrite(slot);
        }
    }

    /// <inheritdoc />
    /// <remarks>Mutant 0 is the original assembly, as kill confirmation asks for.</remarks>
    public async Task<MutantRunResult> RunMutantAsync(int mutantId, IReadOnlyList<string> testIds, TimeSpan timeout, bool freshHost, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        IAssemblyVariants? variants = _variants.GetValueOrDefault(mutantId);
        if (variants is null && mutantId != 0)
        {
            return new MutantRunResult(MutantStatus.Survived, null, TimeSpan.Zero);
        }

        Slot slot = await RentAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (variants is not null)
            {
                (byte[] assembly, byte[]? symbols) = variants.Create(mutantId, Path.Combine(_outputDirectory, variants.AssemblyFileName));
                await PutAsync(slot, variants.AssemblyFileName, assembly, symbols, cancellationToken).ConfigureAwait(false);
            }

            return await RunAsync(slot, testIds, timeout, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (variants is not null)
            {
                string original = Path.Combine(_outputDirectory, variants.AssemblyFileName);
                string pdb = Path.ChangeExtension(original, ".pdb");
                await PutAsync(slot, variants.AssemblyFileName, await File.ReadAllBytesAsync(original, CancellationToken.None).ConfigureAwait(false),
                    File.Exists(pdb) ? await File.ReadAllBytesAsync(pdb, CancellationToken.None).ConfigureAwait(false) : null, CancellationToken.None).ConfigureAwait(false);
            }

            _idle.Writer.TryWrite(slot);
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        _idle.Writer.TryComplete();
        if (!_options.KeepWorkingDirectory)
        {
            TestSandbox.TryDeleteDirectory(_options.WorkingDirectory);
        }

        return ValueTask.CompletedTask;
    }

    private async Task<MutantRunResult> RunAsync(Slot slot, IReadOnlyList<string> testIds, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            TestHost host = await StartHostAsync(slot, cancellationToken).ConfigureAwait(false);
            await using (host.ConfigureAwait(false))
            {
                slot.Ids ??= Keys(await host.DiscoverAsync(cancellationToken).ConfigureAwait(false));
                Dictionary<string, string> asked = testIds.ToDictionary(id => slot.Ids[_keys[id]], id => id, StringComparer.Ordinal);
                HostRunResult run = await host.RunAsync(asked.Keys, stopAtFirstFailure: true, timeout, cancellationToken).ConfigureAwait(false);
                TestResult[] failures = [.. run.Tests.Where(t => t.Outcome == TestOutcome.Failed).OrderBy(t => _keys[asked[t.Id]], StringComparer.Ordinal)];
                if (failures.FirstOrDefault(f => !IsLoadFailure(f.Message)) is { } failure)
                {
                    return new MutantRunResult(MutantStatus.Killed, asked[failure.Id], run.Elapsed);
                }

                return failures.Length > 0 ? new MutantRunResult(MutantStatus.RuntimeError, null, run.Elapsed, $"The changed assembly could not be used: {failures[0].Message}")
                    : new MutantRunResult(run.Tests.Count == 0 ? MutantStatus.RuntimeError : MutantStatus.Survived, null, run.Elapsed);
            }
        }
        catch (HostTimeoutException)
        {
            return new MutantRunResult(MutantStatus.Timeout, null, timeout);
        }
        catch (HostFailedException)
        {
            return new MutantRunResult(MutantStatus.RuntimeError, null, TimeSpan.Zero);
        }
    }

    private string? Fingerprint(DiscoveredTest test) =>
        _options.Fingerprint?.Invoke(test) is not { } fingerprint ? null
        : _options.RunSettings is { } settings ? $"{fingerprint}|runsettings={settings.Fingerprint}" : fingerprint;

    internal static bool IsLoadFailure(string? message) =>
        message is not null && s_loadFailures.Any(f => message.Contains(f, StringComparison.Ordinal));

    /// <summary>Names every test so that the same test has the same name in every sandbox; tests that share one are numbered.</summary>
    private static Dictionary<string, string> Keys(IEnumerable<DiscoveredTest> tests)
    {
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (IGrouping<string, DiscoveredTest> same in tests.GroupBy(t => $"{t.FullyQualifiedName}|{t.ReportName}", StringComparer.Ordinal))
        {
            foreach ((int number, DiscoveredTest test) in same.OrderBy(t => t.LineStart).ThenBy(t => t.Id, StringComparer.Ordinal).Index())
            {
                keys[number == 0 ? same.Key : string.Create(CultureInfo.InvariantCulture, $"{same.Key}|{number}")] = test.Id;
            }
        }

        return keys;
    }

    private async Task<Slot> RentAsync(CancellationToken cancellationToken)
    {
        if (_idle.Reader.TryRead(out Slot? idle))
        {
            return idle;
        }

        int number = Interlocked.Increment(ref _slots);
        if (number > Math.Max(1, _options.Concurrency))
        {
            return await _idle.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        var slot = new Slot(Path.Combine(_options.WorkingDirectory, number.ToString(CultureInfo.InvariantCulture)));
        string[] originals = [.. _variants.Values.Select(v => Path.Combine(_outputDirectory, v.AssemblyFileName)).Distinct(StringComparer.OrdinalIgnoreCase)];
        // Copies, not links, of the assemblies that change: writing one must not reach the original.
        slot.Application = TestSandbox.Create(_options.TestApplicationPath, originals, slot.Directory, out _);
        slot.VsTest = _platforms.IsVsTestProject(slot.Application);
        return slot;
    }

    private async Task<TestHost> StartHostAsync(Slot slot, CancellationToken cancellationToken)
    {
        // The original assembly has no switch and never opens the page.
        ControlPage NewPage() => ControlPage.Create(Path.Combine(slot.Directory, string.Create(CultureInfo.InvariantCulture, $"host-{slot.Hosts++}.ctl")), mutantCount: 0);
        using RunTimings.Scope? scope = _options.Timings?.Measure("host start (architecture)");
        if (!slot.VsTest)
        {
            try
            {
                return await _platforms.StartMtpAsync(slot.Application!, NewPage(), _options.RunSettings, cancellationToken).ConfigureAwait(false);
            }
            catch (HostFailedException) when (_platforms.HasVsTestHost(slot.Application!))
            {
                slot.VsTest = true;
            }
        }

        return await _platforms.StartVsTestAsync(slot.Application!, NewPage(), slot.VsTestCases, _options.RunSettings, cancellationToken).ConfigureAwait(false);
    }

    private static async Task PutAsync(Slot slot, string fileName, byte[] assembly, byte[]? symbols, CancellationToken cancellationToken)
    {
        string path = Path.Combine(Path.GetDirectoryName(slot.Application!)!, fileName);
        await RetryAsync(async () =>
        {
            await File.WriteAllBytesAsync(path, assembly, cancellationToken).ConfigureAwait(false);
            if (symbols is not null)
            {
                await File.WriteAllBytesAsync(Path.ChangeExtension(path, ".pdb"), symbols, cancellationToken).ConfigureAwait(false);
            }
        }, () => Task.Delay(100, cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes files, up to 20 times more when that fails, with a wait before each: on Windows the process that just ended
    /// may hold them a moment longer.
    /// </summary>
    internal static async Task RetryAsync(Func<Task> write, Func<Task> wait)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                await write().ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 20)
            {
                await wait().ConfigureAwait(false);
            }
        }
    }
}

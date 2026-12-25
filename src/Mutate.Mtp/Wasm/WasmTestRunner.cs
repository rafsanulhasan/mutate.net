using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using MutateNet.Core;

namespace MutateNet.Mtp;

/// <summary>
/// Runs a Microsoft.Testing.Platform test application that was compiled to WebAssembly, under Node.js. A browser gives
/// the platform no server to talk to, so every run is a process of its own that runs the whole suite and stops at the first
/// failure. The mutated assembly stands in for the published one as the runtime loads it. The control page (active mutant,
/// hits, hit limit) lies in the program's memory, where the script around it reads it after the run.
/// </summary>
public sealed class WasmTestRunner : ITestRunner
{
    private const string ScriptName = "run-tests.mjs";

    private static readonly string[] s_quiet = ["--no-ansi", "--output", "detailed"];

    private readonly MtpTestRunnerOptions _options;
    private readonly string _node;
    private readonly string _script;
    private readonly string _source;
    private int _runs;

    /// <summary>Creates a runner.</summary>
    /// <param name="options">The same settings as for a test project that runs as a program; those about hosts are not used.</param>
    /// <param name="node">What starts Node.js.</param>
    public WasmTestRunner(MtpTestRunnerOptions options, string node)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _node = node;
        _script = Path.Combine(options.WorkingDirectory, ScriptName);
        _source = Path.GetFileNameWithoutExtension(options.TestApplicationPath);
    }

    /// <inheritdoc />
    public async Task<CoverageResult> RunCoveragePassAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_options.WorkingDirectory);
        await using (Stream script = typeof(WasmTestRunner).Assembly.GetManifestResourceStream(ScriptName)!)
        await using (FileStream file = File.Create(_script))
        {
            await script.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
        }

        (WasmOutcome? outcome, ProcessResult process) = await RunAsync(mutantId: 0, hitLimit: 0, coverage: true, _options.CoverageTimeout, cancellationToken).ConfigureAwait(false);
        string[] names = outcome is null ? [] : [.. outcome.Running.Concat(outcome.Failed).Distinct(StringComparer.Ordinal)];
        if (outcome is null || outcome.Crash is not null || names.Length == 0 || (outcome.ExitCode != 0 && outcome.Failed.Count == 0))
        {
            if (outcome is { Crash: null } && names.Length == 0 && _options.TestFilter is not null)
            {
                throw new NoTestsSelectedException(0);
            }

            string why = process.TimedOut
                ? $"did not finish within {_options.CoverageTimeout.TotalSeconds:0} s"
                : string.Create(CultureInfo.InvariantCulture, $"ran no tests to judge by (exit code {outcome?.ExitCode ?? process.ExitCode})");
            throw new HostFailedException($"{_source}: the tests in WebAssembly {why}:{Environment.NewLine}{Tail(outcome is null ? process.Output + process.Error : outcome.Crash + Environment.NewLine + outcome.Output)}");
        }

        // Which test reached which mutant isn't known: the suite counts as a whole, its hits and time in equal parts.
        int[] reached = [.. outcome.Hits.Keys.Order()];
        int[] hits = [.. reached.Select(id => (int)Math.Ceiling(outcome.Hits[id] / (double)names.Length))];
        TimeSpan each = TimeSpan.FromMilliseconds(outcome.RunMs / names.Length);
        _options.CoverageProgress?.Invoke(new CoverageProgress(_source, names.Length, names.Length, names.Length));
        return new CoverageResult([.. names.Select(n => new TestCoverage(n, n, !outcome.Failed.Contains(n), each, reached, HitCounts: hits))], [])
        {
            RunOverhead = process.Elapsed - TimeSpan.FromMilliseconds(Math.Min(outcome.RunMs, process.Elapsed.TotalMilliseconds)),
        };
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

        long start = Stopwatch.GetTimestamp();
        (WasmOutcome? outcome, ProcessResult process) = await RunAsync(mutantId, hitLimit, coverage: false, timeout, cancellationToken).ConfigureAwait(false);
        TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
        if (process.TimedOut)
        {
            return new MutantRunResult(MutantStatus.Timeout, null, timeout);
        }

        return outcome switch
        {
            { Stopped: 2 } => new MutantRunResult(MutantStatus.HitLimit, null, elapsed, MutantRunResult.EndlessRecursionReason),
            { Stopped: not 0 } => new MutantRunResult(MutantStatus.HitLimit, null, elapsed, MutantRunResult.HitLimitReason(hitLimit)),
            { ExitCode: 0, Crash: null } => new MutantRunResult(MutantStatus.Survived, null, elapsed),
            // A failed test, or a mutant that ended the program.
            _ => new MutantRunResult(MutantStatus.Killed, outcome is { Failed: [string first, ..] } ? first : null, elapsed),
        };
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (!_options.KeepWorkingDirectory)
        {
            TestSandbox.TryDeleteDirectory(_options.WorkingDirectory);
        }

        return ValueTask.CompletedTask;
    }

    private async Task<(WasmOutcome? Outcome, ProcessResult Process)> RunAsync(int mutantId, int hitLimit, bool coverage, TimeSpan timeout, CancellationToken cancellationToken)
    {
        string name = Interlocked.Increment(ref _runs).ToString(CultureInfo.InvariantCulture);
        string requestPath = Path.Combine(_options.WorkingDirectory, name + ".request.json");
        string outcomePath = Path.Combine(_options.WorkingDirectory, name + ".outcome.json");
        var request = new WasmRequest(
            WasmTestApplication.DotnetScript(_options.TestApplicationPath),
            [
                .. s_quiet,
                .. coverage ? (string[])[] : ["--maximum-failed-tests", "1"],
                .. _options.TestFilter is { } filter ? (string[])["--filter", filter.Expression] : [],
            ],
            // The run's own variables win over those of the .runsettings file.
            new Dictionary<string, string>(_options.RunSettings?.EnvironmentVariables ?? new Dictionary<string, string>())
            {
                ["MUTATE_CONTROL_FILE"] = "heap",
                ["MUTATE_ACTIVE_MUTANT"] = mutantId.ToString(CultureInfo.InvariantCulture),
                ["MUTATE_CAPTURE_COVERAGE"] = coverage ? "1" : "0",
                ["MUTATE_HIT_LIMIT"] = hitLimit.ToString(CultureInfo.InvariantCulture),
                ["TESTINGPLATFORM_TELEMETRY_OPTOUT"] = "1",
                ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            },
            new[] { _options.MutatedAssemblyPath }.OfType<string>().Concat(_options.MutatedAssemblyPaths).ToDictionary(p => Path.GetFileName(p), Path.GetFullPath, StringComparer.Ordinal));
        await File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(request, WasmJsonContext.Default.WasmRequest), cancellationToken).ConfigureAwait(false);
        ProcessResult process = await ProcessRunner.RunAsync(_node, [_script, requestPath, outcomePath], _options.WorkingDirectory, null, timeout, cancellationToken).ConfigureAwait(false);
        WasmOutcome? outcome = null;
        if (!process.TimedOut && File.Exists(outcomePath))
        {
            await using FileStream stream = File.OpenRead(outcomePath);
            outcome = await JsonSerializer.DeserializeAsync(stream, WasmJsonContext.Default.WasmOutcome, cancellationToken).ConfigureAwait(false);
        }

        if (!_options.KeepWorkingDirectory)
        {
            File.Delete(requestPath);
            File.Delete(outcomePath);
        }

        return (outcome, process);
    }

    private static string Tail(string text) =>
        string.Join(Environment.NewLine, text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(30));
}

/// <summary>What run-tests.mjs is asked to do.</summary>
internal sealed record WasmRequest(string Dotnet, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment, IReadOnlyDictionary<string, string> Assemblies);

/// <summary>What run-tests.mjs answers.</summary>
/// <param name="ExitCode">The program's exit code; null when it did not get that far.</param>
/// <param name="Crash">What ended the runtime, if anything did.</param>
/// <param name="Running">The tests that started.</param>
/// <param name="Failed">The tests that failed.</param>
/// <param name="Output">The end of what the program printed.</param>
/// <param name="StartMs">How long the runtime took to start.</param>
/// <param name="RunMs">How long the program ran.</param>
/// <param name="Hits">How often each mutant was reached, in the coverage pass.</param>
/// <param name="Stopped">Why the active mutant stopped the run, as on the control page; 0: it did not.</param>
internal sealed record WasmOutcome(int? ExitCode, string? Crash, IReadOnlyList<string> Running, IReadOnlyList<string> Failed, string Output, double StartMs, double RunMs, IReadOnlyDictionary<int, int> Hits, int Stopped);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(WasmRequest))]
[JsonSerializable(typeof(WasmOutcome))]
internal sealed partial class WasmJsonContext : JsonSerializerContext;

using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Mtp.Tests;

/// <summary>What <see cref="WasmTestRunner"/> makes of a run, with a fake program in place of Node.js.</summary>
public sealed class WasmTestRunnerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-wasm-").FullName;
    private readonly FakeCommand _node = new();

    public void Dispose()
    {
        _node.Dispose();
        TestSandbox.TryDeleteDirectory(_root);
    }

    [Fact]
    public async Task Coverage_counts_the_suite_as_a_whole()
    {
        Answer(Outcome(exitCode: 2, running: ["A", "B"], failed: ["B"], runMs: 100, hits: new() { [3] = 5, [1] = 2 }));
        await using WasmTestRunner runner = Runner();

        CoverageResult result = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["A", "B"], result.Tests.Select(t => t.DisplayName));
        Assert.Equal([true, false], result.Tests.Select(t => t.Passed));
        Assert.All(result.Tests, t =>
        {
            Assert.Equal([1, 3], t.CoveredMutantIds);
            // 2 and 5 hits over two tests, rounded up.
            Assert.Equal([1, 3], t.HitCounts);
            Assert.Equal(TimeSpan.FromMilliseconds(50), t.Duration);
        });
    }

    [Fact]
    public async Task Every_run_asks_for_its_mutant_and_the_mutated_assembly()
    {
        Answer(Outcome(exitCode: 0, running: ["A"]));
        string mutated = Path.Combine(_root, "Lib.dll");
        await using WasmTestRunner runner = Runner(mutated);

        await runner.RunMutantAsync(7, ["A"], TimeSpan.FromMinutes(1), freshHost: false, hitLimit: 40, TestContext.Current.CancellationToken);

        using JsonDocument request = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(_root, "work", "1.request.json"), TestContext.Current.CancellationToken));
        JsonElement environment = request.RootElement.GetProperty("environment");
        Assert.Equal("heap", environment.GetProperty("MUTATE_CONTROL_FILE").GetString());
        Assert.Equal("7", environment.GetProperty("MUTATE_ACTIVE_MUTANT").GetString());
        Assert.Equal("0", environment.GetProperty("MUTATE_CAPTURE_COVERAGE").GetString());
        Assert.Equal("40", environment.GetProperty("MUTATE_HIT_LIMIT").GetString());
        Assert.Equal(mutated, request.RootElement.GetProperty("assemblies").GetProperty("Lib.dll").GetString());
        Assert.Equal(WasmTestApplication.DotnetScript(Path.Combine(_root, "App.dll")), request.RootElement.GetProperty("dotnet").GetString());
        Assert.Contains("--maximum-failed-tests", request.RootElement.GetProperty("arguments").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public async Task The_run_settings_add_environment_variables_but_not_those_of_the_run()
    {
        Answer(Outcome(exitCode: 0, running: ["A"]));
        string file = Path.Combine(_root, "test.runsettings");
        await File.WriteAllTextAsync(file, "<RunSettings><RunConfiguration><EnvironmentVariables><REGION>EU</REGION><MUTATE_ACTIVE_MUTANT>1</MUTATE_ACTIVE_MUTANT></EnvironmentVariables></RunConfiguration></RunSettings>", TestContext.Current.CancellationToken);
        await using WasmTestRunner runner = Runner(settings: RunSettings.Load(file));

        await runner.RunMutantAsync(7, ["A"], TimeSpan.FromMinutes(1), freshHost: false, TestContext.Current.CancellationToken);

        using JsonDocument request = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(_root, "work", "1.request.json"), TestContext.Current.CancellationToken));
        JsonElement environment = request.RootElement.GetProperty("environment");
        Assert.Equal("EU", environment.GetProperty("REGION").GetString());
        Assert.Equal("7", environment.GetProperty("MUTATE_ACTIVE_MUTANT").GetString());
    }

    [Fact]
    public void No_framework_reads_the_run_settings_file_in_WebAssembly()
    {
        File.WriteAllText(Path.Combine(_root, "MSTest.TestAdapter.dll"), "");
        string app = Path.Combine(_root, "App.dll");
        Assert.True(RunSettings.IsReadByFramework(app));

        File.WriteAllText(Path.Combine(_root, "dotnet.native.wasm"), "");

        Assert.False(RunSettings.IsReadByFramework(app));
    }

    [Theory]
    [InlineData(0, null, null, 0, MutantStatus.Survived, null)]
    [InlineData(2, "A", null, 0, MutantStatus.Killed, "A")]
    [InlineData(null, null, "RuntimeError: unreachable", 0, MutantStatus.Killed, null)]
    [InlineData(2, "A", null, 1, MutantStatus.HitLimit, null)]
    [InlineData(2, "A", null, 2, MutantStatus.HitLimit, null)]
    public async Task The_outcome_decides(int? exitCode, string? failed, string? crash, int stopped, MutantStatus expected, string? killer)
    {
        Answer(Outcome(exitCode, crash, ["A"], failed is null ? [] : [failed], stopped: stopped));
        await using WasmTestRunner runner = Runner();

        MutantRunResult result = await runner.RunMutantAsync(1, ["A"], TimeSpan.FromMinutes(1), freshHost: false, hitLimit: 10, TestContext.Current.CancellationToken);

        Assert.Equal((expected, killer), (result.Status, result.KillingTestId));
    }

    [Fact]
    public async Task A_run_that_does_not_end_times_out()
    {
        _node.Answer(new FakeAnswer { DelayMilliseconds = 60_000 });
        await using WasmTestRunner runner = Runner();

        MutantRunResult result = await runner.RunMutantAsync(1, ["A"], TimeSpan.FromMilliseconds(300), freshHost: false, TestContext.Current.CancellationToken);

        Assert.Equal(MutantStatus.Timeout, result.Status);
    }

    [Fact]
    public async Task A_mutant_no_test_reaches_starts_nothing()
    {
        await using WasmTestRunner runner = Runner();

        MutantRunResult result = await runner.RunMutantAsync(1, [], TimeSpan.FromMinutes(1), freshHost: false, TestContext.Current.CancellationToken);

        Assert.Equal(MutantStatus.Survived, result.Status);
        Assert.Empty(_node.Starts);
    }

    [Fact]
    public async Task A_runtime_that_does_not_start_is_an_error_with_its_reason()
    {
        Answer(Outcome(exitCode: null, crash: "Node.js v20 can't run this"));
        await using WasmTestRunner runner = Runner();

        HostFailedException exception = await Assert.ThrowsAsync<HostFailedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.StartsWith("App: the tests in WebAssembly ran no tests to judge by", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Node.js v20 can't run this", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "node")]
    [InlineData("", "node")]
    [InlineData("/opt/node", "/opt/node")]
    public void The_variable_names_the_Node_to_use(string? value, string expected) =>
        Assert.Equal(expected, WasmTestApplication.Node(name => name == "MUTATE_NODE" ? value : null));

    [Fact]
    public void The_runtime_beside_it_marks_a_WebAssembly_application()
    {
        string app = Path.Combine(_root, "App.dll");
        Assert.False(WasmTestApplication.Is(app));

        File.WriteAllText(Path.Combine(_root, "dotnet.native.wasm"), "");

        Assert.True(WasmTestApplication.Is(app));
    }

    private static string Outcome(int? exitCode, string? crash = null, string[]? running = null, string[]? failed = null, double runMs = 1, Dictionary<int, int>? hits = null, int stopped = 0, string output = "") =>
        JsonSerializer.Serialize(new { exitCode, crash, running = running ?? [], failed = failed ?? [], output, startMs = 1.0, runMs, hits = hits ?? [], stopped });

    private void Answer(string outcome) =>
        _node.Answer(new FakeAnswer { FileArgument = Path.Combine(_root, "work", "1.request.json"), FileText = outcome });

    private WasmTestRunner Runner(string? mutated = null, RunSettings? settings = null, string? filter = null, bool keep = true, TimeSpan? limit = null, List<CoverageProgress>? progress = null, IReadOnlyList<string>? more = null)
    {
        string work = Path.Combine(_root, "work");
        Directory.CreateDirectory(work);
        return new WasmTestRunner(
            new MtpTestRunnerOptions
            {
                TestApplicationPath = Path.Combine(_root, "App.dll"),
                MutatedAssemblyPath = mutated,
                MutatedAssemblyPaths = more ?? [],
                MutantCount = 9,
                WorkingDirectory = work,
                RunSettings = settings,
                KeepWorkingDirectory = keep,
                TestFilter = filter is null ? null : TestFilter.Parse(filter),
                CoverageTimeout = limit ?? TimeSpan.FromMinutes(2),
                CoverageProgress = progress is null ? null : progress.Add,
            },
            _node.FilePath);
    }

    private JsonElement Request(int run) => JsonElement.Parse(File.ReadAllText(Path.Combine(_root, "work", $"{run}.request.json")));

    private static async Task<string> CoverageErrorAsync(WasmTestRunner runner)
    {
        await using (runner)
        {
            return (await Should.ThrowAsync<HostFailedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken))).Message;
        }
    }

    [Fact]
    public async Task Nothing_comes_back_to_the_callers_context()
    {
        var context = new CallersContext();
        Answer(Outcome(exitCode: 0, running: ["A"]));
        await using WasmTestRunner runner = Runner();

        (await context.CheckAsync(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken))).Tests.ShouldHaveSingleItem();
        Answer(Outcome(exitCode: 0, running: ["A"]));
        await using WasmTestRunner second = Runner();
        MutantRunResult result = await context.CheckAsync(() => second.RunMutantAsync(1, ["A"], TimeSpan.FromMinutes(1), freshHost: false, TestContext.Current.CancellationToken));

        result.Status.ShouldBe(MutantStatus.Survived);
    }

    [Fact]
    public async Task The_coverage_pass_runs_the_script_with_what_it_needs()
    {
        Answer(Outcome(exitCode: 0, running: ["A", "B"]));
        var progress = new List<CoverageProgress>();
        string one = Path.Combine(_root, "One.dll"), two = Path.Combine(_root, "Two.dll");
        await using WasmTestRunner runner = Runner(one, filter: "Category=Fast", progress: progress, more: [two]);

        CoverageResult result = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        string work = Path.Combine(_root, "work"), script = Path.Combine(work, "run-tests.mjs");
        (await File.ReadAllTextAsync(script, TestContext.Current.CancellationToken)).ShouldContain("import", Case.Sensitive);
        _node.Calls.ShouldHaveSingleItem().Arguments.ShouldBe([script, Path.Combine(work, "1.request.json"), Path.Combine(work, "1.outcome.json")]);
        JsonElement request = Request(1), environment = request.GetProperty("environment");
        Assert.Multiple(
            () => request.GetProperty("arguments").EnumerateArray().Select(a => a.GetString()).ShouldBe(["--no-ansi", "--output", "detailed", "--filter", TestFilter.Parse("Category=Fast").Expression]),
            () => request.GetProperty("assemblies").EnumerateObject().Select(a => a.Value.GetString()).ShouldBe([one, two]),
            () => Assert.All((string[])["MUTATE_CAPTURE_COVERAGE", "TESTINGPLATFORM_TELEMETRY_OPTOUT", "DOTNET_CLI_TELEMETRY_OPTOUT"], name => environment.GetProperty(name).GetString().ShouldBe("1")),
            () => progress.ShouldBe([new CoverageProgress("App", 2, 2, 2)]),
            () => result.StaticMutantIds.ShouldBeEmpty());
    }

    [Fact]
    public async Task A_mutants_run_stops_at_the_first_failure()
    {
        Answer(Outcome(exitCode: 0, running: ["A"]));
        await using WasmTestRunner runner = Runner();

        await runner.RunMutantAsync(1, ["A"], TimeSpan.FromMinutes(1), freshHost: false, TestContext.Current.CancellationToken);

        Request(1).GetProperty("arguments").EnumerateArray().Select(a => a.GetString()).ShouldBe(["--no-ansi", "--output", "detailed", "--maximum-failed-tests", "1"]);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1e9, true)]
    public async Task The_start_of_the_runtime_is_the_overhead(double runMs, bool none)
    {
        Answer(Outcome(exitCode: 0, running: ["A"], runMs: runMs));
        await using WasmTestRunner runner = Runner();

        CoverageResult result = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        result.RunOverhead.ShouldBeInRange(none ? TimeSpan.Zero : TimeSpan.FromTicks(1), none ? TimeSpan.FromMilliseconds(1) : TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task Coverage_without_a_verdict_says_why()
    {
        string line = Environment.NewLine;
        Answer(Outcome(exitCode: 7, running: ["A"], output: "\n one \n two\n"));
        (await CoverageErrorAsync(Runner())).ShouldBe($"App: the tests in WebAssembly ran no tests to judge by (exit code 7):{line}one{line}two");

        Answer(Outcome(exitCode: 8, output: "none"));
        (await CoverageErrorAsync(Runner())).ShouldBe($"App: the tests in WebAssembly ran no tests to judge by (exit code 8):{line}none");

        Answer(Outcome(exitCode: null, crash: "crash", running: ["A"], output: "last words"));
        (await CoverageErrorAsync(Runner(filter: "Category=Fast"))).ShouldBe($"App: the tests in WebAssembly ran no tests to judge by (exit code 0):{line}crash{line}last words");

        Answer(Outcome(exitCode: 0, crash: "crash", running: ["A"]));
        (await CoverageErrorAsync(Runner())).ShouldStartWith("App: the tests in WebAssembly ran no tests to judge by (exit code 0):", Case.Sensitive);

        File.Delete(Path.Combine(_root, "work", "1.outcome.json"));
        _node.Answer(new FakeAnswer { Output = "out\n", Error = "error\n", ExitCode = 9 });
        (await CoverageErrorAsync(Runner(filter: "Category=Fast"))).ShouldBe($"App: the tests in WebAssembly ran no tests to judge by (exit code 9):{line}out{line}error");

        _node.Answer(new FakeAnswer { DelayMilliseconds = 60_000 });
        (await CoverageErrorAsync(Runner(limit: TimeSpan.FromSeconds(1)))).ShouldStartWith("App: the tests in WebAssembly did not finish within 1 s:", Case.Sensitive);
    }

    [Fact]
    public async Task A_filter_that_selects_nothing_is_named_as_the_reason()
    {
        Answer(Outcome(exitCode: 8));
        await using WasmTestRunner runner = Runner(filter: "Category=Fast");

        await Should.ThrowAsync<NoTestsSelectedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task What_a_run_wrote_is_deleted_unless_it_is_kept()
    {
        string work = Path.Combine(_root, "work");
        Answer(Outcome(exitCode: 0, running: ["A"]));
        WasmTestRunner runner = Runner(keep: false);
        Directory.Delete(work);

        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        Directory.GetFiles(work).Select(f => Path.GetFileName(f)).ShouldBe(["run-tests.mjs"]);
        await runner.DisposeAsync();
        Directory.Exists(work).ShouldBeFalse();

        WasmTestRunner kept = Runner();
        await kept.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        await kept.DisposeAsync();
        Directory.GetFiles(work).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ShouldBe(["1.outcome.json", "1.request.json", "run-tests.mjs"]);
    }

    [Fact]
    public async Task Options_and_tests_are_needed()
    {
        Should.Throw<ArgumentNullException>(() => new WasmTestRunner(null!, "node")).ParamName.ShouldBe("options");
        await using WasmTestRunner runner = Runner();
        (await Should.ThrowAsync<ArgumentNullException>(() => runner.RunMutantAsync(1, null!, TimeSpan.Zero, freshHost: false, TestContext.Current.CancellationToken))).ParamName.ShouldBe("testIds");
    }

    [Fact]
    public async Task Runs_at_the_same_time_have_files_of_their_own()
    {
        const int Lanes = 4;
        using var together = new Barrier(Lanes);
        _node.Answer(new FakeAnswer { ExitCode = 1 });
        await using WasmTestRunner runner = Runner();

        await Task.WhenAll(Enumerable.Range(0, Lanes).Select(_ => Task.Factory.StartNew(() =>
        {
            together.SignalAndWait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
            runner.RunMutantAsync(1, ["A"], TimeSpan.FromMinutes(1), freshHost: false, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        }, TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

        Directory.GetFiles(Path.Combine(_root, "work"), "*.request.json").Length.ShouldBe(Lanes);
    }
}

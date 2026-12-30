using MutateNet.Core;

namespace MutateNet.JavaScript.Tests;

/// <summary>The runners that start a process per run, end to end on tests/fixtures/tap-calculator.</summary>
public sealed class ProcessRunnerTests
{
    private static readonly string s_sample = Path.Combine(JavaScriptRunnerTests.FindRepositoryRoot(), "tests", "fixtures", "tap-calculator");

    private static async Task<(MutationBuildResult Result, JavaScriptTestRunner Runner)> StartAsync(Func<JavaScriptTestRunnerOptions, JavaScriptTestRunnerOptions>? configure = null)
    {
        Assert.SkipUnless(Directory.Exists(Path.Combine(s_sample, "node_modules", "tsx")), "Run 'npm ci' in tests/fixtures/tap-calculator first.");
        NodeEngine engine;
        try
        {
            engine = NodeEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        MutationBuildResult result = await new JavaScriptLanguageModule(engine).BuildAsync(
            new MutationBuildRequest(Path.Combine(s_sample, "package.json"), Path.Combine(s_sample, ".mutate"), MutationFilter.All),
            TestContext.Current.CancellationToken);
        Assert.Empty(result.Errors);
        var options = new JavaScriptTestRunnerOptions { Engine = engine, ProjectDirectory = s_sample, ExpectedMutants = result.Mutants.Count, Concurrency = 1 };
        return (result, new JavaScriptTestRunner(configure?.Invoke(options) ?? options));
    }

    private static int Mutant(MutationBuildResult result, string original, string replacement) =>
        result.Mutants.First(m => m.OriginalText == original && m.ReplacementText == replacement).Id;

    [Fact]
    public async Task Tap_runs_each_test_file_as_one_test()
    {
        (MutationBuildResult result, JavaScriptTestRunner runner) = await StartAsync();
        await using JavaScriptTestRunner disposed = runner;
        CancellationToken token = TestContext.Current.CancellationToken;

        CoverageResult coverage = await runner.RunCoveragePassAsync(token);

        Assert.Equal("tap", runner.Runner);
        Assert.Equal(["test/calc.test.ts", "test/values.test.ts"], coverage.Tests.Select(t => t.TestId));
        Assert.All(coverage.Tests, t => Assert.True(t.Passed));
        // Every run is a new process, so nothing needs one of its own; both files import LIMIT = 2 * 50.
        Assert.Empty(coverage.StaticMutantIds);
        int limit = Mutant(result, "2 * 50", "2 / 50");
        Assert.All(coverage.Tests, t => Assert.Contains(limit, t.CoveredMutantIds));
        int plus = Mutant(result, "a + b", "a - b");
        Assert.Equal([true, false], coverage.Tests.Select(t => t.CoveredMutantIds.Contains(plus)));

        string[] all = [.. coverage.Tests.Select(t => t.TestId)];
        TimeSpan time = TimeSpan.FromSeconds(30);
        MutantRunResult killed = await runner.RunMutantAsync(limit, all, time, token);
        MutantRunResult survived = await runner.RunMutantAsync(Mutant(result, "value < min", "value <= min"), all, time, token);
        MutantRunResult loop = await runner.RunMutantAsync(Mutant(result, "i++", "i--"), all, time, freshHost: false, hitLimit: 1000, token);

        Assert.Equal((MutantStatus.Killed, "test/values.test.ts"), (killed.Status, killed.KillingTestId));
        Assert.Equal(MutantStatus.Survived, survived.Status);
        Assert.Equal(MutantStatus.HitLimit, loop.Status);
        Assert.StartsWith("Hit limit reached", loop.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tap_runs_only_the_files_it_is_given()
    {
        (MutationBuildResult _, JavaScriptTestRunner runner) = await StartAsync(o => new JavaScriptTestRunnerOptions
        {
            Engine = o.Engine,
            ProjectDirectory = o.ProjectDirectory,
            Concurrency = 1,
            Runner = "tap",
            TestFiles = ["test/values.*"],
            NodeArguments = ["--import", "tsx"],
        });
        await using JavaScriptTestRunner disposed = runner;

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["test/values.test.ts"], coverage.Tests.Select(t => t.TestId));
    }

    [Fact]
    public async Task A_command_covers_every_mutant_and_its_exit_code_decides()
    {
        const string Command = "node --import tsx --test test/calc.test.ts";
        (MutationBuildResult result, JavaScriptTestRunner runner) = await StartAsync(o => new JavaScriptTestRunnerOptions
        {
            Engine = o.Engine,
            ProjectDirectory = o.ProjectDirectory,
            Concurrency = 1,
            Runner = JavaScriptTestRunnerOptions.CommandRunner,
            Command = Command,
        });
        await using JavaScriptTestRunner disposed = runner;
        CancellationToken token = TestContext.Current.CancellationToken;

        TestCoverage test = Assert.Single((await runner.RunCoveragePassAsync(token)).Tests);
        MutantRunResult killed = await runner.RunMutantAsync(Mutant(result, "a + b", "a - b"), [test.TestId], TimeSpan.FromSeconds(30), token);
        MutantRunResult survived = await runner.RunMutantAsync(Mutant(result, "2 * 50", "2 / 50"), [test.TestId], TimeSpan.FromSeconds(30), token);

        Assert.Equal((Command, true), (test.DisplayName, test.Passed));
        Assert.Equal(result.Mutants.Select(m => m.Id), test.CoveredMutantIds);
        Assert.NotNull(test.Fingerprint);
        Assert.Equal(MutantStatus.Killed, killed.Status);
        Assert.Equal(MutantStatus.Survived, survived.Status);
    }

    [Fact]
    public async Task A_command_stops_an_endless_loop_at_its_hit_limit()
    {
        const string Command = "node --import tsx --test test/calc.test.ts";
        (MutationBuildResult result, JavaScriptTestRunner runner) = await StartAsync(o => new JavaScriptTestRunnerOptions
        {
            Engine = o.Engine,
            ProjectDirectory = o.ProjectDirectory,
            Concurrency = 1,
            Runner = JavaScriptTestRunnerOptions.CommandRunner,
            Command = Command,
        });
        await using JavaScriptTestRunner disposed = runner;
        CancellationToken token = TestContext.Current.CancellationToken;
        TestCoverage test = Assert.Single((await runner.RunCoveragePassAsync(token)).Tests);
        Assert.Equal(test.CoveredMutantIds.Count, test.HitCounts!.Count);

        MutantRunResult loop = await runner.RunMutantAsync(Mutant(result, "i++", "i--"), [test.TestId], TimeSpan.FromMinutes(1), freshHost: false, hitLimit: 1000, token);
        MutantRunResult next = await runner.RunMutantAsync(Mutant(result, "a + b", "a - b"), [test.TestId], TimeSpan.FromMinutes(1), freshHost: false, hitLimit: 1000, token);

        Assert.Equal(MutantStatus.HitLimit, loop.Status);
        Assert.StartsWith("Hit limit reached", loop.Reason, StringComparison.Ordinal);
        Assert.True(loop.Duration < TimeSpan.FromSeconds(30), $"took {loop.Duration}");
        Assert.Equal(MutantStatus.Killed, next.Status);
        // On a busy machine the command can take longer to end than it may, and then its process is replaced.
        Assert.InRange(runner.ProcessesStarted, 1, 2);
    }

    [Fact]
    public async Task A_command_that_goes_on_after_the_hit_limit_is_stopped()
    {
        (MutationBuildResult result, JavaScriptTestRunner runner) = await StartAsync(o => new JavaScriptTestRunnerOptions
        {
            Engine = o.Engine,
            ProjectDirectory = o.ProjectDirectory,
            Concurrency = 1,
            Runner = JavaScriptTestRunnerOptions.CommandRunner,
            // Failing tests are followed by a minute of something else.
            Command = "node --import tsx --test test/calc.test.ts || node -e \"setTimeout(Object, 60000)\"",
        });
        await using JavaScriptTestRunner disposed = runner;
        CancellationToken token = TestContext.Current.CancellationToken;
        TestCoverage test = Assert.Single((await runner.RunCoveragePassAsync(token)).Tests);

        for (int run = 0; run < 2; run++)
        {
            MutantRunResult loop = await runner.RunMutantAsync(Mutant(result, "i++", "i--"), [test.TestId], TimeSpan.FromMinutes(1), freshHost: false, hitLimit: 1000, token);

            Assert.Equal(MutantStatus.HitLimit, loop.Status);
            Assert.StartsWith("Hit limit reached", loop.Reason, StringComparison.Ordinal);
            Assert.True(loop.Duration < TimeSpan.FromSeconds(30), $"took {loop.Duration}");
        }

        // Each run left a process that had to be replaced.
        Assert.Equal(2, runner.ProcessesStarted);
    }

    [Fact]
    public async Task A_command_that_waits_forever_ends_at_the_time_limit()
    {
        (MutationBuildResult _, JavaScriptTestRunner runner) = await StartAsync(o => new JavaScriptTestRunnerOptions
        {
            Engine = o.Engine,
            ProjectDirectory = o.ProjectDirectory,
            Concurrency = 1,
            Runner = JavaScriptTestRunnerOptions.CommandRunner,
            // Stands for an await that never completes with the mutant active.
            Command = "node -e \"process.env.MUTATE_ACTIVE_MUTANT > 0 && setInterval(Object, 1000)\"",
        });
        await using JavaScriptTestRunner disposed = runner;
        CancellationToken token = TestContext.Current.CancellationToken;
        TestCoverage test = Assert.Single((await runner.RunCoveragePassAsync(token)).Tests);

        MutantRunResult waits = await runner.RunMutantAsync(1, [test.TestId], TimeSpan.FromSeconds(3), freshHost: false, hitLimit: 1000, token);

        Assert.Equal((MutantStatus.Timeout, null), (waits.Status, waits.Reason));
    }

    [Fact]
    public async Task A_command_that_fails_without_a_mutant_stops_the_run()
    {
        (MutationBuildResult _, JavaScriptTestRunner runner) = await StartAsync(o => new JavaScriptTestRunnerOptions
        {
            Engine = o.Engine,
            ProjectDirectory = o.ProjectDirectory,
            Concurrency = 1,
            Runner = JavaScriptTestRunnerOptions.CommandRunner,
            Command = "exit 3",
        });
        await using JavaScriptTestRunner disposed = runner;

        TestServerFailedException error = await Assert.ThrowsAsync<TestServerFailedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.Contains("'exit 3' ended with exit code 3", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_runner_found_in_package_json_that_cannot_be_used_stops_the_run()
    {
        (MutationBuildResult _, JavaScriptTestRunner runner) = await StartAsync(o => new JavaScriptTestRunnerOptions
        {
            Engine = o.Engine,
            ProjectDirectory = o.ProjectDirectory,
            Concurrency = 1,
            RunnerProblem = name => $"no {name} here",
        });
        await using JavaScriptTestRunner disposed = runner;

        TestServerFailedException error = await Assert.ThrowsAsync<TestServerFailedException>(() => runner.RunCoveragePassAsync(TestContext.Current.CancellationToken));

        Assert.Equal("no tap here", error.Message);
    }
}

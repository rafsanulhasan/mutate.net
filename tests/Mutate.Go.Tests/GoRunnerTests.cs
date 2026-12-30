using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Go.Tests;

/// <summary>
/// End to end on tests/fixtures/go-calculator: mutate-go-core places the mutants, go test -c builds each package's test
/// binary once and the runner runs them per mutant. Skipped when go or the engine is missing.
/// </summary>
public sealed class GoRunnerTests : IDisposable
{
    private readonly string _output = Path.Combine(Path.GetTempPath(), "mutate-go-tests", Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        try
        {
            TestFolder.Delete(_output);
        }
        catch (IOException)
        {
            // A test binary may still hold a file for a moment; the folder is in the temp folder anyway.
        }
    }

    private static GoEngine Engine()
    {
        try
        {
            return GoEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }
    }

    private async Task<(GoLanguageModule Module, MutationBuildResult Result)> BuildAsync(string moduleDirectory)
    {
        var module = new GoLanguageModule(Engine());
        MutationBuildResult result = await module.BuildAsync(
            new MutationBuildRequest(Path.Combine(moduleDirectory, "go.mod"), _output, MutationFilter.All),
            TestContext.Current.CancellationToken);
        Assert.Empty(result.Errors);
        return (module, result);
    }

    private GoTestRunner Runner(GoLanguageModule module) => new(new GoTestRunnerOptions
    {
        Engine = module.Engine,
        Binaries = module.TestBinaries,
        CoverageDirectory = Path.Combine(_output, "coverage"),
    });

    [Fact]
    public async Task Finds_the_samples_mutants_and_test_binaries()
    {
        (GoLanguageModule module, MutationBuildResult result) = await BuildAsync(Sample());

        Assert.Equal("go", result.Language);
        Assert.Equal("example.com/calculator", result.ProjectName);
        Assert.Equal(26, result.Mutants.Count);
        Assert.All(result.Mutants, m => Assert.Equal(MutantStatus.Pending, m.Status));
        Assert.Equal(["example.com/calculator", "example.com/calculator/stats"], module.TestBinaries.Select(b => b.ImportPath).Order());
        Assert.Contains(result.Mutants, m => m.FilePath == "calc.go" && m.OriginalText == "a + b" && m.ReplacementText == "a - b" && m.Location.StartLine == 13);
    }

    [Fact]
    public async Task Coverage_names_the_tests_that_reach_each_mutant()
    {
        (GoLanguageModule module, MutationBuildResult result) = await BuildAsync(Sample());
        await using GoTestRunner runner = Runner(module);

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(8, coverage.Tests.Count);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed, t.DisplayName));
        // Each package's tests share a fingerprint (its _test.go files), so cached and incremental verdicts can be reused.
        Assert.All(coverage.Tests, t => Assert.NotNull(t.Fingerprint));
        Assert.Equal(2, coverage.Tests.Select(t => t.Fingerprint).Distinct().Count());
        Mutant minus = result.Mutants.First(m => m.ReplacementText == "a - b");
        Assert.Equal("example.com/calculator > TestAdd", Assert.Single(coverage.Tests, t => t.CoveredMutantIds.Contains(minus.Id)).DisplayName);
        Mutant plain = result.Mutants.First(m => m.MutatorId == "assign.to-plain" && m.FilePath != "calc.go");
        Assert.Equal("example.com/calculator/stats > TestSum", Assert.Single(coverage.Tests, t => t.CoveredMutantIds.Contains(plain.Id)).DisplayName);
        Mutant negate = result.Mutants.First(m => m.OriginalText == "-value");
        Assert.DoesNotContain(coverage.Tests, t => t.CoveredMutantIds.Contains(negate.Id));
    }

    [Fact]
    public async Task Runs_mutants_against_the_tests()
    {
        (GoLanguageModule module, MutationBuildResult result) = await BuildAsync(Sample());
        await using GoTestRunner runner = Runner(module);
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        string[] all = [.. coverage.Tests.Select(t => t.TestId)];
        CancellationToken token = TestContext.Current.CancellationToken;

        Mutant minus = result.Mutants.First(m => m.ReplacementText == "a - b");
        MutantRunResult killed = await runner.RunMutantAsync(minus.Id, all, TimeSpan.FromSeconds(30), freshHost: false, token);
        Assert.Equal(MutantStatus.Killed, killed.Status);
        Assert.Equal("0:TestAdd", killed.KillingTestId);

        Mutant boundary = result.Mutants.First(m => m.MutatorId == "rel.gt-to-ge");
        Assert.Equal(MutantStatus.Survived, (await runner.RunMutantAsync(boundary.Id, all, TimeSpan.FromSeconds(30), freshHost: false, token)).Status);
    }

    [Fact]
    public async Task An_endless_loop_stops_at_its_hit_limit()
    {
        (GoLanguageModule module, MutationBuildResult result) = await BuildAsync(Sample());
        await using GoTestRunner runner = Runner(module);
        CancellationToken token = TestContext.Current.CancellationToken;
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        Mutant endless = result.Mutants.First(m => m.MutatorId == "update.inc-to-dec" && m.OriginalText == "i++");
        TestCoverage power = Assert.Single(coverage.Tests, t => t.CoveredMutantIds.Contains(endless.Id));
        Assert.Equal("example.com/calculator > TestPower", power.DisplayName);
        // Ten iterations, recorded at each power of two.
        Assert.Equal(8, power.HitCounts![power.CoveredMutantIds.ToList().IndexOf(endless.Id)]);

        MutantRunResult loop = await runner.RunMutantAsync(endless.Id, [power.TestId], TimeSpan.FromMinutes(1), freshHost: false, hitLimit: 1000, token);
        MutantRunResult unlimited = await runner.RunMutantAsync(endless.Id, [power.TestId], TimeSpan.FromSeconds(3), freshHost: false, hitLimit: 0, token);

        Assert.Equal(MutantStatus.HitLimit, loop.Status);
        Assert.StartsWith("Hit limit reached", loop.Reason, StringComparison.Ordinal);
        Assert.True(loop.Duration < TimeSpan.FromSeconds(30), $"took {loop.Duration}");
        Assert.Equal(MutantStatus.Timeout, unlimited.Status);
        Assert.Null(unlimited.Reason);
    }

    [Fact]
    public void Reads_coverage_counts()
    {
        Dictionary<int, long> counts = GoTestRunner.ReadCoverage(["3 1", "3 2", "5 1", "3 4", "7", "x"]);

        Assert.Equal(new Dictionary<int, long> { [3] = 4, [5] = 1, [7] = 1 }, counts);
    }

    [Fact]
    public async Task Leaves_out_mutants_that_do_not_compile()
    {
        string module = Path.Combine(_output, "module");
        Directory.CreateDirectory(module);
        CancellationToken token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Path.Combine(module, "go.mod"), "module example.com/zero\n\ngo 1.24\n", token);
        await File.WriteAllTextAsync(Path.Combine(module, "zero.go"), "package zero\n\nfunc Zero(x int) int {\n\treturn x * 0\n}\n", token);
        await File.WriteAllTextAsync(Path.Combine(module, "zero_test.go"), "package zero\n\nimport \"testing\"\n\nfunc TestZero(t *testing.T) {\n\tif Zero(3) != 0 {\n\t\tt.Fatal(\"not zero\")\n\t}\n}\n", token);

        (_, MutationBuildResult result) = await BuildAsync(module);

        // x / 0 is a division by a constant zero, which go refuses to compile.
        Mutant failed = Assert.Single(result.Mutants, m => m.Status == MutantStatus.CompileError);
        Assert.Equal("x / 0", failed.ReplacementText);
        Assert.Contains("division by zero", failed.StatusReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_mutant_that_waits_forever_ends_at_the_time_limit()
    {
        string module = Path.Combine(_output, "gate");
        Directory.CreateDirectory(module);
        CancellationToken token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Path.Combine(module, "go.mod"), "module example.com/gate\n\ngo 1.24\n", token);
        // The ticker's goroutine keeps Go's own deadlock detector quiet.
        await File.WriteAllTextAsync(Path.Combine(module, "gate.go"), "package gate\n\nimport \"time\"\n\nfunc Enter(free int) int {\n\tgo func() {\n\t\tfor {\n\t\t\ttime.Sleep(time.Second)\n\t\t}\n\t}()\n\tgate := make(chan int, 2)\n\tif free > 0 {\n\t\tgate <- free\n\t}\n\treturn <-gate\n}\n", token);
        await File.WriteAllTextAsync(Path.Combine(module, "gate_test.go"), "package gate\n\nimport \"testing\"\n\nfunc TestEnter(t *testing.T) {\n\tif Enter(1) != 1 {\n\t\tt.Fatal(\"wrong\")\n\t}\n}\n", token);
        (GoLanguageModule built, MutationBuildResult result) = await BuildAsync(module);
        await using GoTestRunner runner = Runner(built);
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        Mutant closed = result.Mutants.First(m => m.OriginalText == "free > 0" && m.ReplacementText == "free <= 0");

        MutantRunResult waits = await runner.RunMutantAsync(closed.Id, [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(3), freshHost: false, hitLimit: 1000, token);

        Assert.Equal((MutantStatus.Timeout, null), (waits.Status, waits.Reason));
    }

    [Fact]
    public async Task Builds_a_module_that_declares_an_old_go_version()
    {
        // A go 1.11 module (hako/durafmt is one) compiles at that language version, so the generated switch file
        // must not use newer syntax such as 0o octal literals.
        string module = Path.Combine(_output, "old");
        Directory.CreateDirectory(module);
        CancellationToken token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Path.Combine(module, "go.mod"), "module example.com/old\n\ngo 1.11\n", token);
        await File.WriteAllTextAsync(Path.Combine(module, "old.go"), "package old\n\nfunc Add(a, b int) int {\n\treturn a + b\n}\n", token);
        await File.WriteAllTextAsync(Path.Combine(module, "old_test.go"), "package old\n\nimport \"testing\"\n\nfunc TestAdd(t *testing.T) {\n\tif Add(1, 2) != 3 {\n\t\tt.Fatal(\"wrong\")\n\t}\n}\n", token);

        (GoLanguageModule built, MutationBuildResult result) = await BuildAsync(module);

        Mutant minus = Assert.Single(result.Mutants, m => m.ReplacementText == "a - b");
        Assert.Equal(MutantStatus.Pending, minus.Status);
        await using GoTestRunner runner = Runner(built);
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        Assert.Equal(MutantStatus.Killed, (await runner.RunMutantAsync(minus.Id, [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(30), freshHost: false, token)).Status);
    }

    [Fact]
    public async Task Package_initialization_is_static_and_runs_every_test()
    {
        string module = Path.Combine(_output, "limits");
        Directory.CreateDirectory(module);
        CancellationToken token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Path.Combine(module, "go.mod"), "module example.com/limits\n\ngo 1.24\n", token);
        await File.WriteAllTextAsync(Path.Combine(module, "limits.go"), "package limits\n\nvar base = 2\n\n// Limit is set while the package initializes.\nvar Limit = base * 50\n\nfunc Under(x int) bool {\n\treturn x < Limit\n}\n", token);
        await File.WriteAllTextAsync(Path.Combine(module, "limits_test.go"), "package limits\n\nimport \"testing\"\n\nfunc TestUnder(t *testing.T) {\n\tif !Under(99) || Under(100) {\n\t\tt.Fatal(\"wrong limit\")\n\t}\n}\n\nfunc TestOther(t *testing.T) {}\n", token);

        (GoLanguageModule built, MutationBuildResult result) = await BuildAsync(module);
        await using GoTestRunner runner = Runner(built);
        SchedulerResult testing = await MutantScheduler.RunAsync(result.Mutants, runner, new SchedulerOptions(), null, token);

        Mutant limit = Assert.Single(result.Mutants, m => m.ReplacementText == "base / 50");
        Assert.True(limit.Static);
        Assert.Equal(2, limit.CoveringTests);
        Assert.Equal(MutantStatus.Killed, limit.Status);
        Assert.All(result.Mutants.Where(m => m.OriginalText == "x < Limit"), m => Assert.False(m.Static));
        Assert.True(testing.StaticTested >= 1);
    }

    [Fact]
    public void A_package_fingerprint_follows_its_test_files_only()
    {
        Directory.CreateDirectory(_output);
        File.WriteAllText(Path.Combine(_output, "calc.go"), "package calc\n");
        File.WriteAllText(Path.Combine(_output, "calc_test.go"), "package calc\n// a\n");
        string? before = GoTestRunner.Fingerprint(_output);
        File.WriteAllText(Path.Combine(_output, "calc.go"), "package calc\n\nfunc X() {}\n");
        string? productionChanged = GoTestRunner.Fingerprint(_output);
        File.WriteAllText(Path.Combine(_output, "calc_test.go"), "package calc\r\n// a\r\n");
        string? lineEndingsChanged = GoTestRunner.Fingerprint(_output);
        File.WriteAllText(Path.Combine(_output, "calc_test.go"), "package calc\n// b\n");

        Assert.NotNull(before);
        Assert.Equal(before, productionChanged);
        Assert.Equal(before, lineEndingsChanged);
        Assert.NotEqual(before, GoTestRunner.Fingerprint(_output));
    }

    [Fact]
    public void Reads_compiler_errors()
    {
        CompilerError[] errors = [.. GoLanguageModule.ParseErrors("# example.com/zero\n.\\zero.go:4:74: invalid operation: division by zero\nstats/stats.go:7:2: x declared and not used\n")];

        Assert.Equal(2, errors.Length);
        Assert.Equal((".\\zero.go", 4, 74), (errors[0].File, errors[0].Line, errors[0].Column));
        Assert.Equal("x declared and not used", errors[1].Message);
    }

    private static string Sample()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
            {
                return Path.Combine(directory.FullName, "tests", "fixtures", "go-calculator");
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}

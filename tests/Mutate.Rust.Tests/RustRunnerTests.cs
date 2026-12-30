using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Rust.Tests;

/// <summary>
/// End to end on tests/fixtures/rust-calculator: mutate-rust-core places the mutants, cargo builds the tests once and the
/// runner runs the test binaries per mutant. Skipped when cargo or the engine is missing.
/// </summary>
public sealed class RustRunnerTests : IDisposable
{
    private readonly string _output = Path.Combine(Path.GetTempPath(), "mutate-rust-tests", Guid.NewGuid().ToString("n"));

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

    private static RustEngine Engine()
    {
        try
        {
            return RustEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }
    }

    private async Task<(RustLanguageModule Module, MutationBuildResult Result)> BuildAsync(string projectDirectory, MutationFilter? filter = null)
    {
        var module = new RustLanguageModule(Engine());
        MutationBuildResult result = await module.BuildAsync(
            new MutationBuildRequest(Path.Combine(projectDirectory, "Cargo.toml"), _output, filter ?? MutationFilter.All),
            TestContext.Current.CancellationToken);
        Assert.Empty(result.Errors);
        return (module, result);
    }

    private RustTestRunner Runner(RustLanguageModule module) => new(new RustTestRunnerOptions
    {
        Binaries = module.TestBinaries,
        PackageDirectory = module.PackageDirectory!,
        CoverageDirectory = Path.Combine(_output, "coverage"),
    });

    [Fact]
    public async Task Finds_the_samples_mutants_and_its_test_binaries()
    {
        (RustLanguageModule module, MutationBuildResult result) = await BuildAsync(Sample());

        Assert.Equal("rust", result.Language);
        Assert.Equal("rust-calculator", result.ProjectName);
        Assert.Equal(67, result.Mutants.Count);
        Assert.All(result.Mutants, m => Assert.Equal(MutantStatus.Pending, m.Status));
        Assert.Equal(["lib", "test collections"], module.TestBinaries.Select(b => b.DisplayName).Order());
        Assert.Contains(result.Mutants, m => m.OriginalText == "a + b" && m.ReplacementText == "a - b" && m.Location.StartLine == 4);
        Assert.Equal(1, File.ReadAllLines(Path.Combine(module.PackageDirectory!, "src", "lib.rs")).Count(l => l.Contains("mod __mutate", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Coverage_names_the_tests_that_reach_each_mutant()
    {
        (RustLanguageModule module, MutationBuildResult result) = await BuildAsync(Sample());
        await using RustTestRunner runner = Runner(module);

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(9, coverage.Tests.Count);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed, t.DisplayName));
        Assert.Empty(coverage.StaticMutantIds);
        Mutant minus = result.Mutants.First(m => m.OriginalText == "a + b" && m.ReplacementText == "a - b" && m.Location.StartLine == 4);
        TestCoverage adds = Assert.Single(coverage.Tests, t => t.CoveredMutantIds.Contains(minus.Id));
        Assert.Equal("lib > tests::adds", adds.DisplayName);
        Mutant sum = result.Mutants.First(m => m.ReplacementText == "total -= value");
        Assert.Equal("test collections > sums", Assert.Single(coverage.Tests, t => t.CoveredMutantIds.Contains(sum.Id)).DisplayName);
    }

    [Fact]
    public async Task Runs_mutants_against_the_tests()
    {
        (RustLanguageModule module, MutationBuildResult result) = await BuildAsync(Sample());
        await using RustTestRunner runner = Runner(module);
        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);
        string[] all = [.. coverage.Tests.Select(t => t.TestId)];
        CancellationToken token = TestContext.Current.CancellationToken;

        Mutant minus = result.Mutants.First(m => m.OriginalText == "a + b" && m.ReplacementText == "a - b" && m.Location.StartLine == 4);
        MutantRunResult killed = await runner.RunMutantAsync(minus.Id, all, TimeSpan.FromSeconds(30), freshHost: false, token);
        Assert.Equal(MutantStatus.Killed, killed.Status);
        Assert.Equal("0:tests::adds", killed.KillingTestId);

        Mutant boundary = result.Mutants.First(m => m.MutatorId == "rel.gt-to-ge");
        Assert.Equal(MutantStatus.Survived, (await runner.RunMutantAsync(boundary.Id, all, TimeSpan.FromSeconds(30), freshHost: false, token)).Status);
    }

    [Fact]
    public async Task An_endless_loop_stops_at_its_hit_limit()
    {
        (RustLanguageModule module, MutationBuildResult result) = await BuildAsync(Sample());
        await using RustTestRunner runner = Runner(module);
        CancellationToken token = TestContext.Current.CancellationToken;
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        Mutant endless = result.Mutants.First(m => m.ReplacementText == "i -= 1");
        TestCoverage power = Assert.Single(coverage.Tests, t => t.CoveredMutantIds.Contains(endless.Id));
        Assert.Equal("lib > tests::raises_to_a_power", power.DisplayName);
        // Ten iterations: a line at each power of two and one when the test's thread ends (unless the process ends first).
        Assert.InRange(power.HitCounts![power.CoveredMutantIds.ToList().IndexOf(endless.Id)], 8, 10);

        MutantRunResult loop = await runner.RunMutantAsync(endless.Id, [power.TestId], TimeSpan.FromMinutes(1), freshHost: false, hitLimit: 1000, token);
        MutantRunResult unlimited = await runner.RunMutantAsync(endless.Id, [power.TestId], TimeSpan.FromSeconds(3), freshHost: false, hitLimit: 0, token);

        Assert.Equal(MutantStatus.HitLimit, loop.Status);
        Assert.StartsWith("Hit limit reached", loop.Reason, StringComparison.Ordinal);
        Assert.True(loop.Duration < TimeSpan.FromSeconds(30), $"took {loop.Duration}");
        // Without a limit it runs to the time limit.
        Assert.Equal(MutantStatus.Timeout, unlimited.Status);
        Assert.Null(unlimited.Reason);
    }

    [Fact]
    public async Task A_mutant_that_waits_forever_ends_at_the_time_limit()
    {
        string crate = Path.Combine(_output, "gate");
        Directory.CreateDirectory(Path.Combine(crate, "src"));
        CancellationToken token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Path.Combine(crate, "Cargo.toml"), "[package]\nname = \"gate\"\nversion = \"0.1.0\"\nedition = \"2021\"\n", token);
        await File.WriteAllTextAsync(Path.Combine(crate, "src", "lib.rs"), """
            pub fn enter(free: i32) -> i32 {
                let (sender, receiver) = std::sync::mpsc::channel();
                if free > 0 {
                    sender.send(free).unwrap();
                }
                receiver.recv().unwrap()
            }

            #[cfg(test)]
            mod tests {
                #[test]
                fn enters() {
                    assert_eq!(super::enter(1), 1);
                }
            }
            """, token);
        (RustLanguageModule module, MutationBuildResult result) = await BuildAsync(crate);
        await using RustTestRunner runner = Runner(module);
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        // The sender is still there, so the receiver waits for it.
        Mutant closed = result.Mutants.First(m => m.OriginalText == "free > 0" && m.ReplacementText == "free < 0");

        MutantRunResult waits = await runner.RunMutantAsync(closed.Id, [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(3), freshHost: false, hitLimit: 1000, token);

        Assert.Equal((MutantStatus.Timeout, null), (waits.Status, waits.Reason));
    }

    [Fact]
    public void Reads_coverage_lines()
    {
        Assert.Equal(("tests::adds", "3", 17, 64L), RustTestRunner.ParseCoverageLine("tests::adds\t3\t17\t64"));
        Assert.Equal(("", "0", 2, 1L), RustTestRunner.ParseCoverageLine("\t0\t2\t1"));
        Assert.Null(RustTestRunner.ParseCoverageLine("tests::adds\t17"));
    }

    [Fact]
    public async Task Leaves_out_mutants_that_do_not_compile()
    {
        string crate = Path.Combine(_output, "crate");
        Directory.CreateDirectory(Path.Combine(crate, "src"));
        await File.WriteAllTextAsync(Path.Combine(crate, "Cargo.toml"), "[package]\nname = \"greeter\"\nversion = \"0.1.0\"\nedition = \"2021\"\n", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(crate, "src", "lib.rs"), """
            pub struct Greeting(pub String);

            pub fn greet(name: &str) -> String {
                String::from("hi ") + name
            }

            pub fn make(name: &str) -> Greeting {
                Greeting(greet(name))
            }

            #[cfg(test)]
            mod tests {
                #[test]
                fn greets() {
                    assert_eq!(super::greet("bo"), "hi bo");
                }
            }
            """, TestContext.Current.CancellationToken);

        (_, MutationBuildResult result) = await BuildAsync(crate);

        // String - &str and String * &str do not exist, and Greeting has no Default.
        Mutant[] failed = [.. result.Mutants.Where(m => m.Status == MutantStatus.CompileError)];
        Assert.Equal(["arith.plus-to-minus", "arith.plus-to-mul", "fn.body-to-value"], failed.Select(m => m.MutatorId).Order());
        Assert.All(failed, m => Assert.StartsWith("error", m.StatusReason, StringComparison.Ordinal));
        Assert.Contains(result.Mutants, m => m.Status == MutantStatus.Pending && m.ReplacementText == "{ String::new() }");
    }

    [Fact]
    public void Reads_libtest_outcomes()
    {
        Dictionary<string, string> outcomes = RustTestRunner.Outcomes("running 3 tests\ntest a::b ... ok\ntest c ... FAILED\r\ntest d ... ignored, slow\n");

        Assert.Equal("ok", outcomes["a::b"]);
        Assert.Equal("FAILED", outcomes["c"]);
        Assert.Equal("ignored", outcomes["d"]);
    }

    [Fact]
    public void Blames_the_innermost_mutant_an_error_points_into()
    {
        var placed = new Dictionary<string, List<(int Id, int Start, int End)>> { ["src/lib.rs"] = [(1, 10, 100), (2, 40, 60), (3, 200, 220)] };
        string package = Path.Combine(Path.GetTempPath(), "ws", "pkg");
        string workspace = Path.Combine(Path.GetTempPath(), "ws");

        Dictionary<int, string> blamed = RustLanguageModule.Blame(
            [new CompilerError("error[E0369]: cannot subtract\n  --> here", [(Path.Combine("pkg", "src", "lib.rs"), 45, 50)])],
            placed,
            package,
            workspace);

        Assert.Equal("error[E0369]: cannot subtract", Assert.Single(blamed, b => b.Key == 2).Value);
        Assert.Single(blamed);
    }

    private static string Sample()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
            {
                return Path.Combine(directory.FullName, "tests", "fixtures", "rust-calculator");
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}

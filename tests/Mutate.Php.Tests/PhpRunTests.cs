using MutateNet.Core;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Php.Tests;

/// <summary>End to end on tests/fixtures/php-calculator. Skipped without PHP, Composer or the engine.</summary>
public sealed class PhpRunTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-php-run-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static PhpEngine Engine()
    {
        try
        {
            return PhpEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }
    }

    private static async Task InstallAsync(string project)
    {
        string? composer = ToolPath.Find("composer", null, Environment.GetEnvironmentVariable);
        Assert.SkipWhen(composer is null, "Composer was not found.");
        ProcessResult install = await ProcessRunner.RunAsync(composer!, ["install", "--quiet", "--no-interaction"], project, null, null, TestContext.Current.CancellationToken);
        Assert.SkipWhen(install.ExitCode != 0, $"composer install failed: {install.Error}");
    }

    private async Task<(PhpLanguageModule Module, MutationBuildResult Result)> BuildAsync(string project)
    {
        var module = new PhpLanguageModule(Engine());
        MutationBuildResult result = await module.BuildAsync(new MutationBuildRequest(project, Path.Combine(_root, "out"), MutationFilter.All), TestContext.Current.CancellationToken);
        return (module, result);
    }

    private static PhpTestRunner Runner(PhpLanguageModule module, bool noFork = false, string? filter = null) => new(new PhpTestRunnerOptions
    {
        Engine = module.Engine,
        SandboxDirectory = module.SandboxDirectory!,
        RuntimeDirectory = module.RuntimeDirectory!,
        AutoloadFile = module.AutoloadFile,
        NoFork = noFork,
        TestFilter = filter is null ? null : TestFilter.Parse(filter),
    });

    private async Task<string> ProjectAsync(string fixture = "php-calculator")
    {
        _ = Engine();
        string project = Path.Combine(_root, "project");
        HandEdits.Copy(HandEdits.Fixture(fixture), project);
        await InstallAsync(project);
        return project;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Verdicts_are_those_of_edits_made_by_hand(bool noFork)
    {
        string project = await ProjectAsync();
        (PhpLanguageModule module, MutationBuildResult result) = await BuildAsync(project);
        Assert.Empty(result.Errors);
        Assert.Equal(("php", "example/calculator"), (result.Language, result.ProjectName));
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.CompileError);

        CoverageResult coverage;
        await using (PhpTestRunner runner = Runner(module, noFork))
        {
            coverage = await HandEdits.JudgeAsync(runner, result.Mutants, TestContext.Current.CancellationToken);
            Assert.True(!noFork || !runner.Forks);
        }

        // The data sets of a test are one test.
        Assert.Equal(5, coverage.Tests.Count);
        Assert.Contains(result.Mutants, m => m.Status == MutantStatus.HitLimit);

        IReadOnlyList<string> wrong = await HandEdits.CheckAsync(
            project,
            _root,
            result.Mutants,
            every: 1,
            copies: 2,
            InstallAsync,
            async copy => (await ProcessRunner.RunAsync(module.Engine.PhpPath, [Path.Combine("vendor", "bin", "phpunit"), "--do-not-cache-result"], copy, null, HandEdits.Limit, TestContext.Current.CancellationToken)).ExitCode == 0);
        Assert.Empty(wrong);
    }

    /// <summary>tests/fixtures/php-kinds has a piece of code for each kind of mutant that only PHP has.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Verdicts_of_every_kind_are_those_of_edits_made_by_hand(bool noFork)
    {
        string project = await ProjectAsync("php-kinds");
        (PhpLanguageModule module, MutationBuildResult result) = await BuildAsync(project);
        result.Errors.ShouldBeEmpty();
        string[] kinds = [.. result.Mutants.Select(m => m.MutatorId).Distinct()];
        Assert.Multiple(
            () => result.Mutants.ShouldNotContain(m => m.Status == MutantStatus.CompileError),
            () => new[]
            {
                "visibility.public-to-protected", "visibility.protected-to-private", "finally.unwrap", "match.arm-removal",
                "nullsafe.removal", "loop.condition-to-false", "regex.remove-caret",
            }.ShouldBeSubsetOf(kinds));

        await using (PhpTestRunner runner = Runner(module, noFork))
        {
            await HandEdits.JudgeAsync(runner, result.Mutants, TestContext.Current.CancellationToken);
            runner.Forks.ShouldBe(!noFork);
        }

        Assert.Multiple(
            () => result.Mutants.ShouldContain(m => m.Status == MutantStatus.Killed),
            () => result.Mutants.ShouldContain(m => m.Status == MutantStatus.Survived));
        IReadOnlyList<string> wrong = await HandEdits.CheckAsync(
            project,
            _root,
            result.Mutants,
            every: noFork ? 7 : 3,
            copies: 4,
            InstallAsync,
            async copy => (await ProcessRunner.RunAsync(module.Engine.PhpPath, [Path.Combine("vendor", "bin", "phpunit"), "--do-not-cache-result"], copy, null, HandEdits.Limit, TestContext.Current.CancellationToken)).ExitCode == 0);
        wrong.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_loop_that_the_mutant_is_not_part_of_does_not_wait_for_the_clock(bool noFork)
    {
        string project = await ProjectAsync();
        await File.WriteAllTextAsync(
            Path.Combine(project, "src", "Digits.php"),
            """
            <?php
            namespace Calculator;
            final class Digits
            {
                public static function count(int $value, int $base): int
                {
                    self::check($base);
                    for ($digits = 1; $value >= $base; $digits++) {
                        $value = intdiv($value, $base);
                    }
                    return $digits;
                }
                private static function check(int $base): void
                {
                    if ($base < 2) {
                        throw new \InvalidArgumentException("base $base");
                    }
                }
            }
            """,
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(project, "tests", "DigitsTest.php"),
            """
            <?php
            namespace Calculator\Tests;
            use Calculator\Digits;
            final class DigitsTest extends \PHPUnit\Framework\TestCase
            {
                public function testBase(): void
                {
                    $this->expectException(\InvalidArgumentException::class);
                    Digits::count(5, 1);
                }
            }
            """,
            TestContext.Current.CancellationToken);
        (PhpLanguageModule module, MutationBuildResult result) = await BuildAsync(project);
        Mutant mutant = result.Mutants.Single(m => m.MutatorId == "statement.call-removal" && m.FilePath.EndsWith("Digits.php", StringComparison.Ordinal));
        await using PhpTestRunner runner = Runner(module, noFork);
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        MutantRunResult stopped = await runner.RunMutantAsync(mutant.Id, [@"Calculator\Tests\DigitsTest::testBase"], TimeSpan.FromMinutes(1), freshHost: false, hitLimit: 1000, TestContext.Current.CancellationToken);

        (stopped.Status, stopped.Reason).ShouldBe((MutantStatus.HitLimit, MutantRunResult.EndlessLoopReason));
    }

    [Fact]
    public async Task A_filter_selects_tests_by_name_and_group()
    {
        (PhpLanguageModule module, MutationBuildResult result) = await BuildAsync(await ProjectAsync());
        Assert.Empty(result.Errors);
        await using PhpTestRunner runner = Runner(module, filter: "Category=slow|FullyQualifiedName=Calculator.Tests.CalculatorTest.testAdds");

        CoverageResult coverage = await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["testAdds", "testSums"], coverage.Tests.Select(t => t.DisplayName.Split("::")[1]).Order());
        await using PhpTestRunner none = Runner(module, filter: "Nothing");
        Assert.Equal(5, (await Assert.ThrowsAsync<NoTestsSelectedException>(() => none.RunCoveragePassAsync(TestContext.Current.CancellationToken))).Discovered);
    }

    [Fact]
    public async Task Missing_packages_are_named()
    {
        string project = Path.Combine(_root, "project");
        Directory.CreateDirectory(project);
        await File.WriteAllTextAsync(Path.Combine(project, "composer.json"), "{}", TestContext.Current.CancellationToken);
        Assert.EndsWith("Run 'composer install' first.", Assert.Single((await BuildAsync(project)).Result.Errors), StringComparison.Ordinal);

        Directory.CreateDirectory(Path.Combine(project, "vendor"));
        await File.WriteAllTextAsync(Path.Combine(project, "vendor", "autoload.php"), "<?php", TestContext.Current.CancellationToken);
        Assert.StartsWith("PHPUnit is not installed", Assert.Single((await BuildAsync(project)).Result.Errors), StringComparison.Ordinal);
    }

    private Task<CodeCoverage> MeasureAsync(PhpEngine engine, string project, string? filter = null, MutationFilter? files = null) => PhpCodeCoverage.MeasureAsync(
        engine, project, files ?? MutationFilter.All, filter is null ? null : TestFilter.Parse(filter), Path.Combine(_root, Guid.NewGuid().ToString("n")), TestContext.Current.CancellationToken);

    private static async Task<bool> HasAsync(PhpEngine engine, string extension) =>
        (await ProcessRunner.RunAsync(engine.PhpPath, ["-r", $"exit(extension_loaded('{extension}') ? 0 : 1);"], ".", null, null, TestContext.Current.CancellationToken)).ExitCode == 0;

    [Fact]
    public async Task Xdebug_tells_lines_branches_and_methods()
    {
        PhpEngine engine = Engine();
        Assert.SkipUnless(await HasAsync(engine, "xdebug"), "Xdebug is not installed.");
        string project = await ProjectAsync();

        ReportCoverage report = (await MeasureAsync(engine, project)).ToReport();

        Assert.Equal("lines 95.0% (19/20) · branches 100.0% (12/12) · methods 87.5% (7/8)", report.Text());
        Assert.Null(report.Note);
        Assert.Equal("src/Calculator.php", Assert.Single(report.Files!).Path);

        // Only the constructor and add().
        ReportCoverage some = (await MeasureAsync(engine, project, "FullyQualifiedName=Calculator.Tests.CalculatorTest.testAdds")).ToReport();
        Assert.Equal((2, 8), (some.Methods!.Covered, some.Methods.Total));

        Assert.True((await MeasureAsync(engine, project, files: MutationFilter.All with { ExcludeFiles = ["src/**"] })).IsEmpty);
    }

    [Fact]
    public async Task Xdebug_tells_traits_ignored_code_and_tests_in_a_process_of_their_own()
    {
        PhpEngine engine = Engine();
        Assert.SkipUnless(await HasAsync(engine, "xdebug"), "Xdebug is not installed.");
        string project = await ProjectAsync();
        await File.WriteAllTextAsync(
            Path.Combine(project, "src", "Shelf.php"),
            """
            <?php
            namespace Calculator;
            trait Sized
            {
                public function size(int $n): int
                {
                    if ($n > 10) {
                        return 1;
                    }
                    return 0;
                }
            }
            final class Shelf
            {
                use Sized;
                public static function apart(int $n): int
                {
                    if ($n > 10) {
                        return 1;
                    }
                    return 0;
                }
                // @codeCoverageIgnoreStart
                public static function ignored(int $n): int
                {
                    return $n > 10 ? 1 : 0;
                }
                // @codeCoverageIgnoreEnd
            }
            """,
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(project, "tests", "ShelfTest.php"),
            """
            <?php
            namespace Calculator\Tests;
            use Calculator\Shelf;
            final class ShelfTest extends \PHPUnit\Framework\TestCase
            {
                public function testSize(): void
                {
                    self::assertSame(1, (new Shelf())->size(50));
                    self::assertSame(1, Shelf::ignored(50));
                }
                /** @runInSeparateProcess */
                #[\PHPUnit\Framework\Attributes\RunInSeparateProcess]
                public function testApart(): void
                {
                    self::assertSame(1, Shelf::apart(50));
                }
            }
            """,
            TestContext.Current.CancellationToken);

        ReportCoverage report = (await MeasureAsync(engine, project, files: MutationFilter.All with { IncludeFiles = ["src/Shelf.php"] })).ToReport();

        // Each `if` went one way, one of them in the process of its own.
        report.Text().ShouldBe("lines 66.7% (4/6) · branches 50.0% (2/4) · methods 100.0% (2/2)");
    }

    [Fact]
    public async Task Xdebug_tells_an_if_that_was_only_true_and_a_closure_that_never_ran()
    {
        PhpEngine engine = Engine();
        Assert.SkipUnless(await HasAsync(engine, "xdebug"), "Xdebug is not installed.");
        string project = await ProjectAsync();
        await File.WriteAllTextAsync(
            Path.Combine(project, "src", "Shop.php"),
            """
            <?php
            namespace Calculator;
            final class Shop
            {
                public static function discount(int $total): int
                {
                    $off = 0;
                    if ($total > 10) {
                        $off = 1;
                    }
                    return $off;
                }
                public static function both(int $total): int
                {
                    if ($total > 10) {
                        $total--;
                    }
                    return $total;
                }
                public static function names(array $all): array
                {
                    return array_map(fn (int $n) => $n + 1, $all);
                }
                public static function sum(array $all): int
                {
                    $sum = 0;
                    foreach ($all as $n) {
                        if ($n > 1) {
                            $sum += $n;
                        }
                    }
                    return $sum;
                }
            }
            """,
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(project, "tests", "ShopTest.php"),
            """
            <?php
            namespace Calculator\Tests;
            use Calculator\Shop;
            final class ShopTest extends \PHPUnit\Framework\TestCase
            {
                public function testHigh(): void
                {
                    self::assertSame(1, Shop::discount(50));
                    self::assertSame(49, Shop::both(50));
                    self::assertSame([], Shop::names([]));
                }
                public function testLow(): void
                {
                    self::assertSame(5, Shop::both(5));
                    self::assertSame(5, Shop::sum([1, 2, 3]));
                }
            }
            """,
            TestContext.Current.CancellationToken);

        ReportFileCoverage file = (await MeasureAsync(engine, project)).ToReport().Files!.Single(f => f.Path == "src/Shop.php");

        Assert.Multiple(
            () => file.UncoveredLines.ShouldBeEmpty(),
            () => file.PartlyCoveredLines.ShouldBe(["8", "22"]),
            // PHP asks twice in a foreach.
            () => file.Branches.ShouldBe(new CoverageFigure(9, 10)),
            () => file.Methods.ShouldBe(new CoverageFigure(4, 5)));
    }

    [Fact]
    public async Task PCOV_tells_lines_and_methods()
    {
        PhpEngine engine = Engine();
        Assert.SkipUnless(!OperatingSystem.IsWindows() && await HasAsync(engine, "pcov"), "PCOV is not installed.");
        string project = await ProjectAsync();

        // The same PHP without Xdebug's ini file.
        ProcessResult ini = await ProcessRunner.RunAsync(engine.PhpPath, ["-r", "echo php_ini_scanned_files();"], ".", null, null, TestContext.Current.CancellationToken);
        string settings = Path.Combine(_root, "ini");
        Directory.CreateDirectory(settings);
        foreach (string file in ini.Output.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(f => !f.Contains("xdebug", StringComparison.Ordinal)))
        {
            File.Copy(file, Path.Combine(settings, Path.GetFileName(file)));
        }

        string php = Path.Combine(_root, "php");
        await File.WriteAllTextAsync(php, $"#!/bin/sh\nPHP_INI_SCAN_DIR=\"{settings}$PHP_INI_SCAN_DIR\" exec '{engine.PhpPath}' \"$@\"\n", TestContext.Current.CancellationToken);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(php, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        ReportCoverage report = (await MeasureAsync(engine with { PhpPath = php }, project)).ToReport();

        Assert.Equal("lines 95.0% (19/20) · branches not measured · methods 87.5% (7/8)", report.Text());
        Assert.Equal(PhpCodeCoverage.NoBranches, report.Note);
    }

    [Fact]
    public async Task Without_an_extension_the_report_says_which_to_install()
    {
        using var php = new FakeCommand(new FakeAnswer());

        CodeCoverage coverage = await MeasureAsync(new PhpEngine(new TreeEngine("core"), php.FilePath), _root);

        Assert.Equal(PhpCodeCoverage.NoDriver, coverage.ToReport().Note);
    }

    [Fact]
    public async Task Without_a_result_the_reason_is_what_PHPUnit_said()
    {
        using var php = new FakeCommand(new FakeAnswer { WhenArgument = "-r", Output = "xdebug" }, new FakeAnswer { ExitCode = 255, Error = "Fatal error\n" });
        using var core = new FakeCommand(new FakeAnswer { Output = "[]" });
        string project = Path.Combine(_root, "project");
        Directory.CreateDirectory(project);
        await File.WriteAllTextAsync(Path.Combine(project, "composer.json"), "{}", TestContext.Current.CancellationToken);
        var engine = new PhpEngine(new TreeEngine(core.FilePath), php.FilePath);

        InvalidOperationException error = await Should.ThrowAsync<InvalidOperationException>(() => MeasureAsync(engine, Path.Combine(project, PhpLanguageModule.ProjectFileName)));

        error.Message.ShouldBe("PHPUnit gave no coverage (exit code 255): Fatal error");
        // The list of tests comes first.
        await Should.ThrowAsync<InvalidOperationException>(() => MeasureAsync(engine, project, "Name=a"));
        php.Calls.Where(c => c.Arguments.Contains("measure") || c.Arguments.Contains("coverage")).Select(c => c.Arguments.First(a => a is "measure" or "coverage")).ShouldBe(["measure", "coverage"]);
    }
}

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

    private async Task<string> ProjectAsync()
    {
        _ = Engine();
        string project = Path.Combine(_root, "project");
        HandEdits.Copy(HandEdits.Fixture("php-calculator"), project);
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
}

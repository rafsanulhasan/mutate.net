using MutateNet.Core;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Java.Tests;

/// <summary>End to end on tests/fixtures/java-calculator. Skipped without a JDK, Maven or the engine.</summary>
public sealed class JavaRunTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-java-run-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Maven => ToolPath.Find("mvn", null, Environment.GetEnvironmentVariable)!;

    private async Task<(JavaLanguageModule Module, MutationBuildResult Result)> BuildAsync(string project)
    {
        Assert.SkipWhen(Maven is null, "Maven was not found.");
        JavaEngine engine;
        try
        {
            engine = JavaEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        var module = new JavaLanguageModule(engine);
        MutationBuildResult result = await module.BuildAsync(new MutationBuildRequest(project, Path.Combine(_root, "out"), MutationFilter.All), TestContext.Current.CancellationToken);
        return (module, result);
    }

    private JavaTestRunner Runner(JavaLanguageModule module, string? filter = null) => new(new JavaTestRunnerOptions
    {
        Engine = module.Engine,
        Setup = module.Tests!,
        WorkDirectory = Path.Combine(_root, "run"),
        TestFilter = filter is null ? null : TestFilter.Parse(filter),
    });

    [Fact]
    public async Task Verdicts_are_those_of_edits_made_by_hand()
    {
        string project = Path.Combine(_root, "project");
        HandEdits.Copy(HandEdits.Fixture("java-calculator"), project);
        (JavaLanguageModule module, MutationBuildResult result) = await BuildAsync(project);
        Assert.Empty(result.Errors);
        Assert.Equal(("java", "calculator"), (result.Language, result.ProjectName));
        Assert.Equal(["5 * 2", "a + b"], result.Mutants.Where(m => m.Status == MutantStatus.CompileError).Select(m => m.OriginalText));

        CoverageResult coverage;
        await using (JavaTestRunner runner = Runner(module))
        {
            coverage = await HandEdits.JudgeAsync(runner, result.Mutants, TestContext.Current.CancellationToken);
        }

        // The two cases of a parameterized test are one test.
        Assert.Equal(6, coverage.Tests.Count);
        Assert.All(coverage.Tests, t => Assert.EndsWith("CalculatorTest.java", t.SourceFile, StringComparison.Ordinal));
        Assert.Equal("100, 50", result.Mutants.Single(m => m.RunsOncePerProcess && m.Status == MutantStatus.Survived).OriginalText[9..^1]);
        Assert.Contains(result.Mutants, m => m.Status == MutantStatus.HitLimit);

        IReadOnlyList<string> wrong = await HandEdits.CheckAsync(
            project,
            _root,
            result.Mutants,
            every: 6,
            copies: 2,
            async copy => Assert.True(await TestAsync(copy)),
            copy => TestAsync(copy, "-o"));
        Assert.Empty(wrong);
    }

    private static async Task<bool> TestAsync(string project, params string[] options) =>
        (await ProcessRunner.RunAsync(Maven, ["-q", "-B", .. options, "test"], project, null, HandEdits.Limit * 6, TestContext.Current.CancellationToken)).ExitCode == 0;

    [Fact]
    public async Task A_filter_selects_tests_by_name_and_tag()
    {
        (JavaLanguageModule module, MutationBuildResult result) = await BuildAsync(HandEdits.Fixture("java-calculator"));
        Assert.Empty(result.Errors);
        await using (JavaTestRunner runner = Runner(module, "Category=slow|Name~adds"))
        {
            Assert.Equal(["calculator.CalculatorTest.adds", "calculator.CalculatorTest.addsTheFee"], (await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).Tests.Select(t => t.DisplayName).Order());
        }

        await using JavaTestRunner none = Runner(module, "Nothing");
        Assert.Equal(6, (await Assert.ThrowsAsync<NoTestsSelectedException>(() => none.RunCoveragePassAsync(TestContext.Current.CancellationToken))).Discovered);
    }

    [Fact]
    public async Task A_project_that_does_not_build_says_what_Maven_says()
    {
        string project = Path.Combine(_root, "project");
        HandEdits.Copy(HandEdits.Fixture("java-calculator"), project);
        await File.AppendAllTextAsync(Path.Combine(project, "src", "main", "java", "calculator", "Calculator.java"), "broken", TestContext.Current.CancellationToken);

        (_, MutationBuildResult result) = await BuildAsync(project);

        string error = Assert.Single(result.Errors);
        Assert.StartsWith("mvn could not build the project and its tests (exit code 1):", error, StringComparison.Ordinal);
        Assert.Contains("Calculator.java", error, StringComparison.Ordinal);
    }
}

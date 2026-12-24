using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Cpp.Tests;

/// <summary>End to end on tests/fixtures/c-calculator and cpp-calculator. Skipped without CMake, a compiler or the engine.</summary>
public sealed class CppRunTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-cpp-run-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private async Task<(CppLanguageModule Module, MutationBuildResult Result)> BuildAsync(string project, string output = "out", MutationFilter? filter = null)
    {
        CppEngine engine;
        try
        {
            engine = CppEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        var module = new CppLanguageModule(engine);
        MutationBuildResult result = await module.BuildAsync(new MutationBuildRequest(project, Path.Combine(_root, output), filter ?? MutationFilter.All), TestContext.Current.CancellationToken);
        Assert.SkipWhen(result.Errors.Any(e => e.Contains("COMPILER", StringComparison.Ordinal)), "No compiler was found.");
        return (module, result);
    }

    private CppTestRunner Runner(CppLanguageModule module, string? filter = null) => new(new CppTestRunnerOptions
    {
        Setup = module.Tests!,
        CoverageDirectory = Path.Combine(_root, "coverage"),
        TestFilter = filter is null ? null : TestFilter.Parse(filter),
    });

    [Theory]
    [InlineData("c-calculator", "c", 5, new[] { "found - copy" })]
    [InlineData("cpp-calculator", "cpp", 4, new[] { "a + b", "total + value" })]
    public async Task Verdicts_are_those_of_edits_made_by_hand(string fixture, string language, int tests, string[] doNotCompile)
    {
        (CppLanguageModule module, MutationBuildResult result) = await BuildAsync(HandEdits.Fixture(fixture));
        Assert.Empty(result.Errors);
        Assert.Equal((language, "calculator"), (result.Language, result.ProjectName));
        Assert.Equal(doNotCompile, result.Mutants.Where(m => m.Status == MutantStatus.CompileError).Select(m => m.OriginalText));

        CoverageResult coverage;
        await using (CppTestRunner runner = Runner(module))
        {
            coverage = await HandEdits.JudgeAsync(runner, result.Mutants, TestContext.Current.CancellationToken);
        }

        Assert.Equal(tests, coverage.Tests.Count);
        Assert.Contains(result.Mutants, m => m.Status == MutantStatus.HitLimit);

        IReadOnlyList<string> wrong = await HandEdits.CheckAsync(
            HandEdits.Fixture(fixture),
            _root,
            result.Mutants,
            every: 3,
            copies: 2,
            async copy =>
            {
                // An edit may give a warning; mutate.net turns those off too.
                string lists = Path.Combine(copy, "CMakeLists.txt");
                await File.WriteAllTextAsync(lists, (await File.ReadAllTextAsync(lists)).Replace("-Werror", "", StringComparison.Ordinal));
                Assert.True(await RunAsync(module.Engine.CMakePath, copy, "-S", copy, "-B", Path.Combine(copy, "build"), "-DCMAKE_BUILD_TYPE=Debug"));
            },
            async copy => await RunAsync(module.Engine.CMakePath, copy, "--build", Path.Combine(copy, "build"), "--config", "Debug")
                && await RunAsync(module.Engine.CTestPath, copy, "--test-dir", Path.Combine(copy, "build"), "-C", "Debug"));
        Assert.Empty(wrong);
    }

    private static async Task<bool> RunAsync(string program, string directory, params string[] arguments) =>
        (await ProcessRunner.RunAsync(program, arguments, directory, null, HandEdits.Limit, TestContext.Current.CancellationToken)).ExitCode == 0;

    [Fact]
    public async Task A_filter_selects_tests_by_name_and_label()
    {
        (CppLanguageModule module, MutationBuildResult result) = await BuildAsync(HandEdits.Fixture("c-calculator"));
        Assert.Empty(result.Errors);
        await using CppTestRunner runner = Runner(module, "Category=slow|Name=add");

        Assert.Equal(["add", "find"], (await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).Tests.Select(t => t.DisplayName).Order());
        await using CppTestRunner none = Runner(module, "Nothing");
        Assert.Equal(5, (await Assert.ThrowsAsync<NoTestsSelectedException>(() => none.RunCoveragePassAsync(TestContext.Current.CancellationToken))).Discovered);
    }

    [Fact]
    public async Task A_later_run_builds_files_without_mutants_again()
    {
        string project = Path.Combine(_root, "project");
        HandEdits.Copy(HandEdits.Fixture("c-calculator"), project);
        foreach (string file in Directory.GetFiles(project, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-1));
        }

        (CppLanguageModule first, MutationBuildResult all) = await BuildAsync(project);
        Assert.Empty(all.Errors);
        (CppLanguageModule second, MutationBuildResult none) = await BuildAsync(project, filter: new MutationFilter { ExcludeFiles = ["**/calculator.c"] });
        Assert.Empty(none.Errors);
        Assert.Empty(none.Mutants);

        // An object left from the first build would still count its mutants.
        await using CppTestRunner runner = new(new CppTestRunnerOptions { Setup = second.Tests! with { MutantCount = all.Mutants.Count }, CoverageDirectory = Path.Combine(_root, "coverage") });
        Assert.All((await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).Tests, t => Assert.Empty(t.CoveredMutantIds));
    }

    [Fact]
    public async Task A_project_without_tests_says_how_to_add_them()
    {
        string project = Path.Combine(_root, "project");
        Directory.CreateDirectory(project);
        await File.WriteAllTextAsync(Path.Combine(project, "CMakeLists.txt"), "cmake_minimum_required(VERSION 3.15)\nproject(empty C)\nadd_library(empty a.c)\n", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(project, "a.c"), "int f(int a) { return a; }\n", TestContext.Current.CancellationToken);

        (_, MutationBuildResult result) = await BuildAsync(project);

        Assert.StartsWith("CTest finds no tests in this project.", Assert.Single(result.Errors), StringComparison.Ordinal);
    }
}

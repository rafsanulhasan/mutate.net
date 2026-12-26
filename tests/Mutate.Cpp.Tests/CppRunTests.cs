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

    private async Task<(CppLanguageModule Module, ReportCoverage Report)> MeasureAsync(string fixture, string? filter = null, string? compiler = null)
    {
        CppEngine engine = (await BuildAsync(HandEdits.Fixture("c-calculator"), "probe", MutationFilter.All with { ExcludeFiles = ["**"] })).Module.Engine;
        var module = new CppLanguageModule(engine) { Variables = compiler is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["CMAKE_CXX_COMPILER"] = compiler } };
        string output = Path.Combine(_root, "out");
        MutationBuildResult result = await module.BuildAsync(new MutationBuildRequest(HandEdits.Fixture(fixture), output, MutationFilter.All), TestContext.Current.CancellationToken);
        Assert.Empty(result.Errors);
        Assert.True(module.Configured.IsCompletedSuccessfully);
        return (module, (await CppCodeCoverage.MeasureAsync(module, HandEdits.Fixture(fixture), MutationFilter.All, filter is null ? null : TestFilter.Parse(filter), output, TestContext.Current.CancellationToken)).ToReport());
    }

    [Theory]
    [InlineData("c-calculator", "lines 89.3% (25/28) · branches 81.3% (13/16) · methods 80.0% (4/5)", "src/calculator.c", "Name=add")]
    [InlineData("cpp-calculator", "lines 100.0% (32/32) · branches 90.0% (18/20) · methods 100.0% (7/7)", "src/calculator.cpp src/calculator.hpp", "Name=account")]
    public async Task Coverage_is_what_gcov_tells_of_the_code_without_mutants(string fixture, string figures, string files, string filter)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "GCC is the usual compiler on Linux only.");
        (_, ReportCoverage report) = await MeasureAsync(fixture);

        Assert.Equal((figures, null), (report.Text(), report.Note));
        Assert.Equal(files, string.Join(' ', report.Files!.Select(f => f.Path)));

        // The counts of the run before are gone.
        (_, ReportCoverage none) = await MeasureAsync(fixture, filter);
        Assert.True(none.Lines!.Covered < report.Lines!.Covered);
    }

    [Fact]
    public async Task Clang_has_counters_of_its_own()
    {
        string? clang = Tree.ToolPath.Find("clang++", null, Environment.GetEnvironmentVariable);
        Assert.SkipWhen(clang is null, "Clang was not found.");
        string source = Path.Combine(_root, "a.cpp");
        await File.WriteAllTextAsync(source, "int main() { return 0; }\n", TestContext.Current.CancellationToken);
        Assert.SkipUnless(await RunAsync(clang!, _root, "-fprofile-instr-generate", source), "Clang's profile library is not installed.");

        (_, ReportCoverage report) = await MeasureAsync("cpp-calculator", compiler: clang);

        Assert.Equal(("lines 92.9% (39/42) · branches 90.9% (20/22) · methods 85.7% (6/7)", null), (report.Text(), report.Note));
    }

    [Fact]
    public void Gcovs_text_is_read_as_a_person_reads_the_code()
    {
        const string Text = """
                    -:    0:Source:src/a.cpp
                    -:    0:Graph:a.gcno
                    -:    1:#include "b.hpp"
            function _Z1fi called 2 returned 100% blocks executed 100%
                    2:    3:int f(int x) {
                   2*:    4:  if (g(x)) return h();
            call    0 returned 2
            branch  1 taken 2 (fallthrough)
            branch  2 taken 0 (throw)
            branch  3 taken 0 (fallthrough)
            branch  4 taken 2
            unconditional  5 taken 2
                #####:    5:  return 1;
                =====:    6:}
            function _GLOBAL__sub_I_x called 1 returned 100% blocks executed 100%
                    1:    8:X x;
            function _ZN1AD0Ev called 0 returned 0% blocks executed 0%
            function _ZN1AD2Ev called 1 returned 100% blocks executed 100%
                    1:    9:A::~A() { }
                =====:   10:  catch (...) { log(); }
                    -:    0:Source:/usr/include/vector
            function _Zv called 1 returned 100% blocks executed 100%
                    1:   20:void v();
            branch  0 taken 1
            """;
        var coverage = new CodeCoverage();

        string root = OperatingSystem.IsWindows() ? @"C:\p" : "/p";
        CppCodeCoverage.ReadGcov(Text, root, root, new HashSet<string> { "src/a.cpp" }, coverage);

        ReportFileCoverage file = Assert.Single(coverage.ToReport().Files!);
        Assert.Equal((4, 6), (file.Lines!.Covered, file.Lines.Total));
        Assert.Equal((1, 2), (file.Branches!.Covered, file.Branches.Total));
        Assert.Equal((2, 2), (file.Methods!.Covered, file.Methods.Total));
        Assert.Equal(["5", "10"], file.UncoveredLines);
        Assert.Equal(["4"], file.PartlyCoveredLines);
    }

    [Fact]
    public async Task A_GoogleTest_program_runs_once_and_test_by_test_after_a_crash()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("The stand-in for a GoogleTest program is a shell script.");
            return;
        }

        string log = Path.Combine(_root, "log.txt");
        string program = Path.Combine(_root, "tests");
        await File.WriteAllTextAsync(
            program,
            $"#!/bin/sh\n# --gtest_list_tests\ncase \"$*\" in *list_tests*) printf 'S.\\n  A\\n  B\\n'; exit;; esac\necho \"$* $LLVM_PROFILE_FILE\" >> '{log}'\ncase \"$*\" in *S.A:S.B*) exit $CODE;; esac\n",
            TestContext.Current.CancellationToken);
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        Assert.Equal(["--gtest_filter=S.A:S.B counts", "x counts"], await RunOnceAsync("1"));
        Assert.Equal(["--gtest_filter=S.A counts", "--gtest_filter=S.A:S.B counts", "--gtest_filter=S.B counts", "x counts"], await RunOnceAsync("134"));

        async Task<IEnumerable<string>> RunOnceAsync(string exitCode)
        {
            File.Delete(log);
            CTest test = new() { Name = "all", Command = [program], Directory = _root, Environment = new Dictionary<string, string?> { ["CODE"] = exitCode } };
            await using var runner = new CppTestRunner(new CppTestRunnerOptions
            {
                Setup = new CppTestSetup([test, test with { Name = "other", Command = [program, "x"], WillFail = true }], 0, ""),
                CoverageDirectory = _root,
                Environment = new Dictionary<string, string?> { ["LLVM_PROFILE_FILE"] = "counts" },
            });
            await runner.RunOnceAsync(TestContext.Current.CancellationToken);
            return (await File.ReadAllLinesAsync(log, TestContext.Current.CancellationToken)).Order(StringComparer.Ordinal);
        }
    }
}

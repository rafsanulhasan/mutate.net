using MutateNet.Core;

namespace MutateNet.Python.Tests;

/// <summary>
/// End to end on samples/python-calculator: mutate-py-core places the mutants, Python compiles them and pytest
/// runs them through mutate.net's plugin. Skipped when the engine, Python or pytest is missing.
/// </summary>
public sealed class PythonRunnerTests : IDisposable
{
    private readonly string _output = Path.Combine(Path.GetTempPath(), "mutate-python-tests", Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_output, recursive: true);
        }
        catch (IOException)
        {
            // A worker may still hold a file for a moment; the folder is in the temp folder anyway.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private async Task<(PythonLanguageModule Module, MutationBuildResult Result)> BuildAsync(string projectDirectory)
    {
        PythonEngine engine;
        try
        {
            engine = PythonEngine.Locate(projectDirectory);
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        var module = new PythonLanguageModule(engine);
        MutationBuildResult result = await module.BuildAsync(
            new MutationBuildRequest(Path.Combine(projectDirectory, "pyproject.toml"), Path.Combine(_output, "out"), MutationFilter.All),
            TestContext.Current.CancellationToken);
        if (result.Errors.Any(e => e.StartsWith("pytest is not installed", StringComparison.Ordinal)))
        {
            Assert.Skip(result.Errors[0]);
        }

        Assert.Empty(result.Errors);
        return (module, result);
    }

    private PythonTestRunner Runner(PythonLanguageModule module) => new(new PythonTestRunnerOptions
    {
        Engine = module.Engine,
        SandboxDirectory = module.SandboxDirectory!,
        RuntimeDirectory = module.RuntimeDirectory!,
        CoverageFile = Path.Combine(_output, "coverage.json"),
        Concurrency = 2,
    });

    [Fact]
    public async Task Finds_the_samples_mutants()
    {
        (_, MutationBuildResult result) = await BuildAsync(Sample());

        Assert.Equal("python", result.Language);
        Assert.Equal("calculator", result.ProjectName);
        Assert.Equal(65, result.Mutants.Count);
        Assert.All(result.Mutants, m => Assert.Equal(MutantStatus.Pending, m.Status));
        Assert.Contains(result.Mutants, m => m.FilePath == "calculator/core.py" && m.OriginalText == "a + b" && m.ReplacementText == "a - b" && m.Location.StartLine == 5);
        Assert.Contains(result.Mutants, m => m.MutatorId == "number.increment" && m.ReplacementText == "case 1:");
        Assert.DoesNotContain(result.Mutants, m => m.FilePath == "calculator/__init__.py");
    }

    [Fact]
    public async Task Runs_mutants_against_the_tests()
    {
        (PythonLanguageModule module, MutationBuildResult result) = await BuildAsync(Sample());
        await using PythonTestRunner runner = Runner(module);
        CancellationToken token = TestContext.Current.CancellationToken;

        CoverageResult coverage = await runner.RunCoveragePassAsync(token);

        Assert.Equal(8, coverage.Tests.Count);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed, t.DisplayName));
        Mutant minus = result.Mutants.First(m => m.ReplacementText == "a - b");
        TestCoverage add = Assert.Single(coverage.Tests, t => t.CoveredMutantIds.Contains(minus.Id));
        Assert.Equal("tests/test_core.py::test_add", add.TestId);
        Mutant negate = result.Mutants.First(m => m.OriginalText == "-value");
        Assert.DoesNotContain(coverage.Tests, t => t.CoveredMutantIds.Contains(negate.Id));

        string[] all = [.. coverage.Tests.Select(t => t.TestId)];
        MutantRunResult killed = await runner.RunMutantAsync(minus.Id, all, TimeSpan.FromSeconds(60), freshHost: false, token);
        Assert.Equal(MutantStatus.Killed, killed.Status);
        Assert.Equal("tests/test_core.py::test_add", killed.KillingTestId);

        Mutant boundary = result.Mutants.First(m => m.MutatorId == "rel.gt-to-ge" && m.FilePath == "calculator/core.py");
        Assert.Equal(MutantStatus.Survived, (await runner.RunMutantAsync(boundary.Id, all, TimeSpan.FromSeconds(60), freshHost: false, token)).Status);

        // The same worker runs the next mutant with the switch moved on.
        Assert.Equal(MutantStatus.Killed, (await runner.RunMutantAsync(minus.Id, all, TimeSpan.FromSeconds(60), freshHost: false, token)).Status);
        MutantRunResult fresh = await runner.RunMutantAsync(minus.Id, all, TimeSpan.FromSeconds(60), freshHost: true, token);
        Assert.Equal(MutantStatus.Killed, fresh.Status);
        Assert.Equal("tests/test_core.py::test_add", fresh.KillingTestId);
    }

    [Fact]
    public async Task Runs_import_time_mutants_in_a_fresh_process()
    {
        string project = Path.Combine(_output, "project");
        Directory.CreateDirectory(Path.Combine(project, "tests"));
        CancellationToken token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Path.Combine(project, "pyproject.toml"), "[project]\nname = \"limits\"\n\n[tool.pytest.ini_options]\npythonpath = [\".\"]\n", token);
        await File.WriteAllTextAsync(Path.Combine(project, "limits.py"), "LIMIT = 10\n\n\ndef over(value):\n    return value > LIMIT\n", token);
        await File.WriteAllTextAsync(Path.Combine(project, "tests", "test_limits.py"), "from limits import LIMIT, over\n\n\ndef test_limit():\n    assert LIMIT == 10\n    assert over(11)\n", token);

        (PythonLanguageModule module, MutationBuildResult result) = await BuildAsync(project);
        await using PythonTestRunner runner = Runner(module);
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);

        Mutant limit = result.Mutants.First(m => m.MutatorId == "number.increment" && m.OriginalText == "10");
        Assert.True(limit.RunsOncePerProcess);
        Assert.Contains(limit.Id, coverage.StaticMutantIds);
        MutantRunResult run = await runner.RunMutantAsync(limit.Id, [.. coverage.Tests.Select(t => t.TestId)], TimeSpan.FromSeconds(60), freshHost: false, token);
        Assert.Equal(MutantStatus.Killed, run.Status);
    }

    [Fact]
    public void Blames_the_mutant_a_syntax_error_points_into()
    {
        string sandbox = Path.Combine(_output, "blame");
        Directory.CreateDirectory(sandbox);
        File.WriteAllText(Path.Combine(sandbox, "m.py"), "x = 1\ny = ((é) if __mutate__(4) else (2))\n");
        var placed = new Dictionary<string, List<(int Id, int Start, int End)>> { ["m.py"] = [(4, 11, 35)] };

        Dictionary<int, string> blamed = PythonLanguageModule.Blame([new CompileError("m.py", 2, 8, "invalid syntax")], placed, sandbox);

        Assert.Equal("m.py:2:8: invalid syntax", Assert.Single(blamed).Value);
    }

    private static string Sample()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
            {
                return Path.Combine(directory.FullName, "samples", "python-calculator");
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}

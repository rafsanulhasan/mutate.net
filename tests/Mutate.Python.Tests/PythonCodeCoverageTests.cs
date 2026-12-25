using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Python.Tests;

/// <summary>The code coverage of a Python project, on tests/fixtures/python-calculator with the real pytest, and with a fake Python.</summary>
public sealed class PythonCodeCoverageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-python-coverage-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Lines_branches_and_functions_are_those_the_tests_run()
    {
        string project = HandEdits.Fixture("python-calculator");
        PythonEngine engine;
        try
        {
            engine = PythonEngine.Locate(project);
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        ReportCoverage report = (await PythonCodeCoverage.MeasureAsync(engine, project, MutationFilter.All, _root, TestContext.Current.CancellationToken)).ToReport();

        Assert.SkipWhen(report.Note == PythonCodeCoverage.NoMonitoring, PythonCodeCoverage.NoMonitoring);
        Assert.Equal("lines 96.3% (52/54) · branches 100.0% (22/22) · methods 81.8% (9/11)", report.Text());
        Assert.Null(report.Note);
        Assert.Equal(["35"], report.Files!.Single(f => f.Path == "calculator/core.py").UncoveredLines);
    }

    [Fact]
    public async Task An_older_Python_has_no_figures()
    {
        using var python = new FakeCommand(new FakeAnswer { ExitCode = 1 });

        CodeCoverage coverage = await PythonCodeCoverage.MeasureAsync(new PythonEngine("core", python.FilePath), _root, MutationFilter.All, _root, TestContext.Current.CancellationToken);

        Assert.Equal(PythonCodeCoverage.NoMonitoring, coverage.ToReport().Note);
        Assert.Single(python.Calls);
    }

    [Fact]
    public async Task Without_a_result_the_reason_is_what_pytest_said()
    {
        using var python = new FakeCommand(new FakeAnswer { WhenArgument = "pytest", ExitCode = 4, Error = "bad option\n" }, new FakeAnswer());
        using var core = new FakeCommand(new FakeAnswer { Output = "[]" });
        string project = Path.Combine(_root, "project");
        Directory.CreateDirectory(project);
        await File.WriteAllTextAsync(Path.Combine(project, "pyproject.toml"), "", TestContext.Current.CancellationToken);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => PythonCodeCoverage.MeasureAsync(new PythonEngine(core.FilePath, python.FilePath), Path.Combine(project, "pyproject.toml"), MutationFilter.All, Path.Combine(_root, "work"), TestContext.Current.CancellationToken));

        Assert.Equal("pytest gave no figures (exit code 4): bad option", error.Message);
    }
}

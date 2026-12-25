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

    [Fact]
    public async Task Pytest_runs_once_in_a_copy_with_the_plugin()
    {
        string project = Path.Combine(_root, "project"), work = Path.Combine(_root, "work"), copy = Path.Combine(work, "src"), runtime = Path.Combine(work, "runtime"), files = Path.Combine(work, "files.json"), result = Path.Combine(work, "result.json");
        Directory.CreateDirectory(project);
        await File.WriteAllTextAsync(Path.Combine(project, "shop.py"), "", TestContext.Current.CancellationToken);
        // Tests that fail have figures too.
        using var python = new FakeCommand(
            new FakeAnswer { WhenArgument = "pytest", ExitCode = 1, FileVariable = "MUTATE_RESULT", FileText = """{ "files": { "shop.py": { "lines": [[1, 1], [2, 0]] } } }""" },
            new FakeAnswer());
        using var core = new FakeCommand(new FakeAnswer { Output = """["shop.py"]""" });

        CodeCoverage coverage = await new CallersContext().CheckAsync(() => PythonCodeCoverage.MeasureAsync(
            new PythonEngine(core.FilePath, python.FilePath), project, new MutationFilter { IncludeFiles = ["*.py"], ExcludeMutators = ["string.*"] }, work, TestContext.Current.CancellationToken));

        Assert.Equal("lines 50.0% (1/2)", coverage.ToReport().Text()[..17]);
        Assert.Equal(["files", "--root", project, "--mutate", "*.py"], Assert.Single(core.Calls).Arguments);
        Assert.Equal("""["shop.py"]""", (await File.ReadAllTextAsync(files, TestContext.Current.CancellationToken)).Trim());
        Assert.True(File.Exists(Path.Combine(copy, "shop.py")));
        string plugin = Path.GetFileNameWithoutExtension(Assert.Single(Directory.GetFiles(runtime)));
        Assert.Equal(["-c", "import sys; sys.exit(not hasattr(sys, 'monitoring'))"], python.Calls[0].Arguments);
        FakeCall tests = python.Calls[1];
        Assert.Equal(["-m", "pytest", "-p", plugin, "-p", "no:cacheprovider", "-q", "--no-header"], tests.Arguments);
        Assert.Equal((copy, files, result), (tests.Variables["MUTATE_ROOT"], tests.Variables["MUTATE_FILES"], tests.Variables["MUTATE_RESULT"]));
        Assert.StartsWith(runtime, tests.Variables["PYTHONPATH"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Arguments_are_required()
    {
        await Assert.ThrowsAsync<ArgumentNullException>("engine", () => PythonCodeCoverage.MeasureAsync(null!, "", MutationFilter.All, "", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>("filter", () => PythonCodeCoverage.MeasureAsync(new PythonEngine("", ""), "", null!, "", TestContext.Current.CancellationToken));
    }
}

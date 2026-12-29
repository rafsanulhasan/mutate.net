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
        Assert.Equal("lines 96.3% (52/54) · branches 100.0% (22/22) · methods 75.0% (9/12)", report.Text());
        Assert.Null(report.Note);
        Assert.Equal(["35"], report.Files!.Single(f => f.Path == "calculator/core.py").UncoveredLines);

        string shop = Path.Combine(_root, "shop");
        Directory.CreateDirectory(shop);
        await File.WriteAllTextAsync(Path.Combine(shop, "pyproject.toml"), "", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(shop, "shop.py"),
            """
            def run(n):
                never = lambda x: x + 1
                once = lambda x: x + 2
                nested = once(n) + sum(map(lambda q: q, [])) + (lambda a: (lambda b: b))(1)(2)
                if n > 10:
                    n = 1
                return nested + n


            def one(): return 1


            def two(): return 2
            """,
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(shop, "test_shop.py"), "import shop\n\n\ndef test_run():\n    assert shop.run(50) + shop.two() == 57\n", TestContext.Current.CancellationToken);

        ReportFileCoverage lambdas = (await PythonCodeCoverage.MeasureAsync(engine, shop, new MutationFilter { IncludeFiles = ["shop.py"] }, Path.Combine(_root, "work"), TestContext.Current.CancellationToken)).ToReport().Files!.ShouldHaveSingleItem();

        Assert.Multiple(
            () => lambdas.UncoveredLines.ShouldBeEmpty(),
            // Lambdas nobody called, an if that was only true, and a function within a line.
            () => lambdas.PartlyCoveredLines.ShouldBe(["2", "4-5", "10"]),
            () => lambdas.Methods.ShouldBe(new CoverageFigure(5, 8)),
            () => lambdas.Branches.ShouldBe(new CoverageFigure(1, 2)));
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

        InvalidOperationException error = await Should.ThrowAsync<InvalidOperationException>(() => PythonCodeCoverage.MeasureAsync(new PythonEngine(core.FilePath, python.FilePath), Path.Combine(project, "pyproject.toml"), MutationFilter.All, Path.Combine(_root, "work"), TestContext.Current.CancellationToken));

        error.Message.ShouldBe("pytest gave no figures (exit code 4): bad option");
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

        Assert.Multiple(
            () => coverage.ToReport().Text()[..17].ShouldBe("lines 50.0% (1/2)"),
            () => core.Calls.ShouldHaveSingleItem().Arguments.ShouldBe(["files", "--root", project, "--mutate", "*.py"]));
        (await File.ReadAllTextAsync(files, TestContext.Current.CancellationToken)).Trim().ShouldBe("""["shop.py"]""");
        File.Exists(Path.Combine(copy, "shop.py")).ShouldBeTrue();
        string plugin = Path.GetFileNameWithoutExtension(Directory.GetFiles(runtime).ShouldHaveSingleItem());
        python.Calls[0].Arguments.ShouldBe(["-c", "import sys; sys.exit(not hasattr(sys, 'monitoring'))"]);
        FakeCall tests = python.Calls[1];
        Assert.Multiple(
            () => tests.Arguments.ShouldBe(["-m", "pytest", "-p", plugin, "-p", "no:cacheprovider", "-q", "--no-header"]),
            () => (tests.Variables["MUTATE_ROOT"], tests.Variables["MUTATE_FILES"], tests.Variables["MUTATE_RESULT"]).ShouldBe((copy, files, result)),
            () => tests.Variables["PYTHONPATH"].ShouldStartWith(runtime, Case.Sensitive));
    }

    [Fact]
    public async Task Arguments_are_required()
    {
        (await Should.ThrowAsync<ArgumentNullException>(() => PythonCodeCoverage.MeasureAsync(null!, "", MutationFilter.All, "", TestContext.Current.CancellationToken))).ParamName.ShouldBe("engine");
        (await Should.ThrowAsync<ArgumentNullException>(() => PythonCodeCoverage.MeasureAsync(new PythonEngine("", ""), "", null!, "", TestContext.Current.CancellationToken))).ParamName.ShouldBe("filter");
    }
}

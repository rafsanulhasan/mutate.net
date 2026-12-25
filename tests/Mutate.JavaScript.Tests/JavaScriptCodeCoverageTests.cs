using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.JavaScript.Tests;

/// <summary>The code coverage of a JavaScript project: with the real engine on tests/fixtures/mocha-calculator, and with a fake one.</summary>
public sealed class JavaScriptCodeCoverageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-js-coverage-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Lines_branches_and_functions_are_those_the_tests_run()
    {
        string project = HandEdits.Fixture("mocha-calculator");
        Assert.SkipUnless(Directory.Exists(Path.Combine(project, "node_modules")), "Run 'npm ci' in tests/fixtures/mocha-calculator.");
        NodeEngine engine;
        try
        {
            engine = NodeEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        ReportCoverage report = (await JavaScriptCodeCoverage.MeasureAsync(
            new JavaScriptTestRunnerOptions { Engine = engine, ProjectDirectory = project }, Path.Combine(_root, "work"), TestContext.Current.CancellationToken)).ToReport();

        Assert.Equal("lines 88.2% (15/17) · branches 60.0% (6/10) · methods 71.4% (5/7)", report.Text());
        Assert.Null(report.Note);
    }

    [Fact]
    public async Task The_engine_gets_the_files_and_the_test_runner()
    {
        using var node = new FakeCommand(new FakeAnswer { ExitCode = 1, Error = "no tests\n" });
        var options = new JavaScriptTestRunnerOptions
        {
            Engine = new NodeEngine(node.FilePath, "cli.mjs"),
            ProjectDirectory = _root,
            Runner = "mocha",
            Filter = MutationFilter.All with { IncludeFiles = ["a.js"], ExcludeMutators = ["arith.*"] },
        };

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => JavaScriptCodeCoverage.MeasureAsync(options, _root, TestContext.Current.CancellationToken));

        Assert.Equal("the test runner gave no coverage (exit code 1): no tests", error.Message);
        Assert.Equal(["cli.mjs", "coverage", "--root", _root, "--mutate", "a.js", "--out", Path.Combine(_root, "coverage.json"), "--runner", "mocha"], Assert.Single(node.Calls).Arguments);
    }

    [Fact]
    public async Task The_figures_are_those_the_engine_wrote()
    {
        (await Should.ThrowAsync<ArgumentNullException>(() => JavaScriptCodeCoverage.MeasureAsync(null!, _root, TestContext.Current.CancellationToken))).ParamName.ShouldBe("options");
        using var node = new FakeCommand(new FakeAnswer { ExitCode = 1, FileArgument = "--out", FileText = """{ "files": { "a.js": { "lines": [[1, 1], [2, 0]] } } }""" });
        string work = Path.Combine(_root, "new", "work");
        var options = new JavaScriptTestRunnerOptions { Engine = new NodeEngine(node.FilePath, "cli.mjs"), ProjectDirectory = _root };

        CodeCoverage coverage = await new CallersContext().CheckAsync(() => JavaScriptCodeCoverage.MeasureAsync(options, work, TestContext.Current.CancellationToken));

        coverage.ToReport().Lines.ShouldBe(new CoverageFigure(1, 2));
        FakeCall call = node.Calls.ShouldHaveSingleItem();
        (call.Variables["NO_COLOR"], call.Variables["FORCE_COLOR"]).ShouldBe(("1", "0"));
    }
}

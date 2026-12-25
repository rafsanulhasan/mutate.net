using MutateNet.Core;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Php.Tests;

/// <summary><see cref="PhpCodeCoverage"/> with a fake PHP and engine: what it asks of them, step by step.</summary>
public sealed class PhpCodeCoverageTests : IDisposable
{
    private const string Figures = """{ "files": { "src/a.php": { "lines": [[1, 1], [2, 0]] }, "src/other.php": { "lines": [[1, 1]] } } }""";
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-php-coverage-").FullName;
    private readonly FakeCommand _core = new(new FakeAnswer { Output = """["src/a.php"]""" });
    private readonly FakeCommand _php = new();

    private string Project => Path.Combine(_root, "shop");

    private string Work => Path.Combine(_root, "work");

    private string Copy => Path.Combine(Work, "src");

    private string Script => Path.Combine(Work, "runtime", "mutate_phpunit.php");

    private string Request => Path.Combine(Work, "request.json");

    public PhpCodeCoverageTests()
    {
        Directory.CreateDirectory(Path.Combine(Project, "src"));
        File.WriteAllText(Path.Combine(Project, "src", "a.php"), "<?php");
        File.WriteAllText(Path.Combine(Project, "composer.json"), """{ "autoload": { "psr-4": { "Shop\\": "src/" } }, "config": { "vendor-dir": "lib" } }""");
    }

    public void Dispose()
    {
        _core.Dispose();
        _php.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private Task<CodeCoverage> MeasureAsync(string? filter = null) => PhpCodeCoverage.MeasureAsync(
        new PhpEngine(new TreeEngine(_core.FilePath), _php.FilePath), Project, new MutationFilter { IncludeFiles = ["src/**"] }, filter is null ? null : TestFilter.Parse(filter), Work, TestContext.Current.CancellationToken);

    private void Answers(string driver) => _php.Answer(
        new FakeAnswer { WhenArgument = "-r", Output = driver + "\n" },
        new FakeAnswer { WhenArgument = "coverage", FilePath = Path.Combine(Work, "tests.json"), FileText = """{ "tests": { "Shop\\Tests\\CartTest::testAdds": { "groups": ["fast"] }, "Shop\\Tests\\CartTest::testSums": { "groups": [] } } }""" },
        // Tests that fail have figures too.
        new FakeAnswer { WhenArgument = "measure", FilePath = Path.Combine(Work, "coverage.json"), FileText = Figures, ExitCode = 1 });

    [Theory]
    [InlineData("xdebug", "true", null, new[] { "-d", "pcov.enabled=0" })]
    [InlineData("pcov", "false", PhpCodeCoverage.NoBranches, new[] { "-d", "pcov.enabled=1", "-d" })]
    public async Task All_tests_run_once_in_a_copy(string driver, string branches, string? note, string[] options)
    {
        Answers(driver);

        ReportCoverage report = (await new CallersContext().CheckAsync(() => MeasureAsync())).ToReport();

        Assert.Multiple(
            () => (report.Lines, report.Note).ShouldBe((new CoverageFigure(1, 2), note)),
            () => report.Files!.Select(f => f.Path).ShouldBe(["src/a.php"]),
            () => _php.Calls.Count.ShouldBe(2));
        FakeCall run = _php.Calls[1];
        Assert.Multiple(
            () => run.Arguments.ShouldBe([.. options, .. driver == "pcov" ? ["pcov.directory=" + Copy] : Array.Empty<string>(), Script, "measure", Request, Path.Combine(Work, "coverage.json")]),
            () => (run.Variables["MUTATE_AUTOLOAD"], run.Variables["XDEBUG_MODE"]).ShouldBe(("lib/autoload.php", "coverage")),
            () => run.Variables["PHP_INI_SCAN_DIR"].ShouldEndWith(Path.Combine("runtime", "ini"), Case.Sensitive));
        (await File.ReadAllTextAsync(Request, TestContext.Current.CancellationToken)).ShouldBe($$"""{"tests":null,"sources":["src"],"branches":{{branches}}}""");
        Assert.Multiple(
            () => File.Exists(Path.Combine(Copy, "src", "a.php")).ShouldBeTrue(),
            () => _core.Calls.ShouldHaveSingleItem().Arguments.ShouldBe(["files", "--language", "php", "--root", Project, "--source", "src", "--mutate", "src/**"]));
    }

    [Theory]
    [InlineData("Category=fast")]
    [InlineData("Name~Adds")]
    public async Task A_filter_chooses_from_the_tests_that_PHPUnit_lists(string filter)
    {
        Answers("xdebug");

        await MeasureAsync(filter);

        Assert.Multiple(
            () => _php.Calls[1].Arguments[1..].ShouldBe(["coverage", Path.Combine(Work, "tests.json")]),
            () => _php.Calls[1].Variables["XDEBUG_MODE"].ShouldBe("off"),
            () => Directory.Exists(Path.Combine(Work, "hits")).ShouldBeTrue());
        (await File.ReadAllTextAsync(Request, TestContext.Current.CancellationToken)).ShouldStartWith("""{"tests":["Shop\\Tests\\CartTest::testAdds"],""", Case.Sensitive);
    }

    [Fact]
    public async Task Arguments_are_required()
    {
        (await Should.ThrowAsync<ArgumentNullException>(() => PhpCodeCoverage.MeasureAsync(null!, "", MutationFilter.All, null, "", TestContext.Current.CancellationToken))).ParamName.ShouldBe("engine");
        (await Should.ThrowAsync<ArgumentNullException>(() => PhpCodeCoverage.MeasureAsync(new PhpEngine(new TreeEngine(""), ""), "", null!, null, "", TestContext.Current.CancellationToken))).ParamName.ShouldBe("filter");
    }
}

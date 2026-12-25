using MutateNet.Core;
using MutateNet.Mtp;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>Which .runsettings file a run uses, with fake builds and tests: the option, the setting and the project's own.</summary>
public sealed class RunSettingsOptionTests : IDisposable
{
    private const string Fast = "<RunSettings><RunConfiguration><TestCaseFilter>Category=Fast</TestCaseFilter></RunConfiguration><DataCollectionRunSettings /><LoggerRunSettings /></RunSettings>";

    private readonly CliSandbox _cli = new();

    public RunSettingsOptionTests()
    {
        _cli.WriteShop();
        // The tests run through an adapter that reads the file.
        _cli.Write("tests/Shop.Tests/bin/NUnit3.TestAdapter.dll");
    }

    public void Dispose() => _cli.Dispose();

    private Task<(int Exit, string Output, string Error)> RunAsync(params string[] args) =>
        _cli.RunAsync(["--project", "src/Shop/Shop.csproj", "--concurrency", "1", "--reporter", "json", .. args]);

    private MtpTestRunnerOptions Used => Assert.Single(_cli.RunnerOptions);

    private void ProjectNames(string file) => _cli.NamedRunSettings["Shop.Tests"] = new ProjectRunSettings(null, _cli.PathOf(file));

    [Theory]
    [InlineData("--runsettings")]
    [InlineData("--settings")]
    public async Task The_option_names_a_file_and_wins_over_the_rest(string option)
    {
        string given = _cli.Write("given.runsettings", Fast);
        _cli.Write("mutate.json", """{ "runSettings": "missing.runsettings" }""");
        ProjectNames("missing.runsettings");

        (int exit, string output, string error) = await RunAsync(option, "given.runsettings", "--test-filter", "Name~A", "--verbose");

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal(given, Used.RunSettings?.Path);
        Assert.Equal("(Name~A)&(Category=Fast)", Used.TestFilter?.Expression);
        Assert.Contains("  Shop.Tests: settings from given.runsettings\n", output, StringComparison.Ordinal);
        Assert.Contains("Shop.Tests: not used from given.runsettings: LoggerRunSettings, DataCollectionRunSettings\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("note:", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_setting_is_relative_to_its_file()
    {
        string given = _cli.Write("ci/given.runsettings", Fast);
        _cli.Write("ci/mutate.json", """{ "project": "../src/Shop/Shop.csproj", "runSettings": "given.runsettings" }""");

        (int exit, _, string error) = await _cli.RunAsync("--config", "ci/mutate.json", "--reporter", "json");

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal(given, Used.RunSettings?.Path);
        Assert.Equal("Category=Fast", Used.TestFilter?.Expression);
    }

    [Fact]
    public async Task Without_either_the_project_decides()
    {
        string own = _cli.Write("own.runsettings", Fast);
        ProjectNames("own.runsettings");

        (int exit, string output, _) = await RunAsync();

        Assert.Equal(0, exit);
        Assert.Equal(own, Used.RunSettings?.Path);
        Assert.Contains("  Shop.Tests: settings from own.runsettings, which the project names\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task None_leaves_out_the_projects_file()
    {
        ProjectNames("missing.runsettings");

        (int exit, string output, _) = await RunAsync("--runsettings", "none");

        Assert.Equal(0, exit);
        Assert.Null(Used.RunSettings);
        Assert.Null(Used.TestFilter);
        Assert.DoesNotContain("runsettings", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_that_cannot_be_used_stops_the_run()
    {
        (int exit, _, string error) = await RunAsync("--runsettings", "gone.runsettings");
        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.UsageError, "The .runsettings file ~/gone.runsettings does not exist. (--runsettings, or \"runSettings\" in mutate.json)\n")),
            () => _cli.BuiltTests.ShouldBeEmpty());

        (exit, _, error) = await RunAsync("--runsettings", "a\0b");
        Assert.Multiple(
            () => exit.ShouldBe(CliApp.UsageError),
            () => error.ShouldEndWith(" (--runsettings, or \"runSettings\" in mutate.json)\n", Case.Sensitive));

        ProjectNames("gone.runsettings");
        (exit, _, error) = await RunAsync();
        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Failure, "Shop.Tests.csproj names a .runsettings file that cannot be used. The .runsettings file ~/gone.runsettings does not exist. Pass another with --runsettings, or --runsettings none to run without it.\n")),
            () => _cli.RunnerOptions.ShouldBeEmpty());
    }

    [Fact]
    public async Task A_test_project_that_is_not_there_stops_the_run()
    {
        (int exit, _, string error) = await RunAsync("--test-project", "none/**");

        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.UsageError, "No test project matches 'none/**'.\n")),
            () => _cli.BuiltTests.ShouldBeEmpty());
    }

    [Fact]
    public async Task A_framework_that_does_not_read_the_file_is_pointed_out()
    {
        File.Delete(_cli.PathOf("tests", "Shop.Tests", "bin", "NUnit3.TestAdapter.dll"));
        _cli.Write("given.runsettings", "<RunSettings />");

        (_, string output, _) = await RunAsync("--runsettings", "given.runsettings");

        Assert.Contains("note: the test framework of Shop.Tests does not read .runsettings files. Only the environment variables and the TestCaseFilter in it have an effect.\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_is_not_used_is_said_only_when_there_is_something()
    {
        _cli.Write("given.runsettings", "<RunSettings />");

        (_, string output, _) = await RunAsync("--runsettings", "given.runsettings", "--verbose");

        Assert.Multiple(
            () => output.ShouldContain("settings from given.runsettings\n", Case.Sensitive),
            () => output.ShouldNotContain("not used from"));
    }

    [Fact]
    public async Task Filters_are_named_with_or_without_what_they_say()
    {
        TestFilter given = TestFilter.Parse("Name=A");
        RunSettings settings = RunSettings.Load(_cli.Write("own.runsettings", Fast));
        RunSettings none = RunSettings.Load(_cli.Write("none.runsettings", "<RunSettings />"));
        var selection = new RunSettingsSelection();
        TestBuild[] tests = [new("Plain"), new("First"), new("Second")];
        CliHost host = _cli.Host with
        {
            ProjectRunSettings = (project, _, _) => Task.FromResult(new ProjectRunSettings(null, project switch
            {
                "Plain" => _cli.PathOf("none.runsettings"),
                "First" => _cli.PathOf("own.runsettings"),
                _ => _cli.Write("second.runsettings", Fast),
            })),
        };
        selection.Prepare(tests, new Dictionary<string, string>(), host, TestContext.Current.CancellationToken);
        foreach (TestBuild test in tests)
        {
            (await selection.FindAsync(test, test.Project + ".dll", new StepReporter(TextWriter.Null, false, _cli.Time))).ShouldBeNull();
        }

        Assert.Multiple(
            () => RunSettingsSelection.DescribeFilter(given, settings, withExpression: false).ShouldBe("--test-filter with TestCaseFilter of own.runsettings"),
            () => RunSettingsSelection.DescribeFilter(given, settings, withExpression: true).ShouldBe("--test-filter \"Name=A\" with TestCaseFilter \"Category=Fast\" of own.runsettings"),
            () => RunSettingsSelection.DescribeFilter(given, none, withExpression: false).ShouldBe("--test-filter"),
            () => RunSettingsSelection.DescribeFilter(null, null, withExpression: false).ShouldBe(""),
            // The first of the test projects that has one.
            () => selection.DescribeFilter(null, tests.Select(t => t.Project + ".dll")).ShouldBe("TestCaseFilter \"Category=Fast\" of own.runsettings"));
    }

    [Theory]
    [InlineData(null, "TestCaseFilter \"Category=Fast\" of given.runsettings matches none of the 12 tests found.")]
    [InlineData("Name=A", "--test-filter \"Name=A\" with TestCaseFilter \"Category=Fast\" of given.runsettings matches none of the 12 tests found.")]
    public async Task Filters_that_match_no_test_are_named(string? filter, string message)
    {
        _cli.Write("given.runsettings", Fast);
        _cli.Runner.Coverage = () => new CoverageResult([], []) { Discovered = 12 };

        (int exit, _, string error) = await RunAsync(["--runsettings", "given.runsettings", .. filter is null ? Array.Empty<string>() : ["--test-filter", filter]]);

        Assert.Equal(CliApp.UsageError, exit);
        Assert.StartsWith(message, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_option_can_turn_off_the_setting_and_starts_from_the_current_folder()
    {
        string given = _cli.Write("given.runsettings", Fast);
        _cli.Write("ci/mutate.json", """{ "project": "../src/Shop/Shop.csproj", "runSettings": "missing.runsettings" }""");

        (int offExit, _, string offError) = await _cli.RunAsync("--config", "ci/mutate.json", "--reporter", "json", "--runsettings", "none");
        (int givenExit, _, string givenError) = await _cli.RunAsync("--config", "ci/mutate.json", "--reporter", "json", "--runsettings", "given.runsettings");

        Assert.Multiple(
            () => (offExit, offError).ShouldBe((0, "")),
            () => (givenExit, givenError).ShouldBe((0, "")),
            () => _cli.RunnerOptions.Select(o => o.RunSettings?.Path).ShouldBe([null, given]));
    }

    [Theory]
    [InlineData(null, "\n  Shop.Tests: 5 tests; coverage pass\n")]
    [InlineData("Name=A", "\n  Shop.Tests: --test-filter selected 5 of 9 tests; coverage pass\n")]
    public async Task The_coverage_pass_says_what_the_filter_left(string? filter, string expected)
    {
        _cli.Host = _cli.Host with
        {
            DotnetRunner = options =>
            {
                options.CoverageProgress!(new CoverageProgress("Shop.Tests", 0, 5, 9));
                return _cli.Runner;
            },
        };

        (_, string output, _) = await RunAsync(filter is null ? [] : ["--test-filter", filter]);

        output.ShouldContain(expected, Case.Sensitive);
    }
}

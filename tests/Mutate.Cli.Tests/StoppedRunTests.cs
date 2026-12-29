using System.Globalization;
using MutateNet.Core;
using MutateNet.Mtp;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>What a run leaves behind when it is asked to stop, when it is killed, and when memory runs out.</summary>
public sealed class StoppedRunTests : IDisposable
{
    private readonly CliSandbox _cli = new();
    private readonly CancellationTokenSource _stop = new();

    public StoppedRunTests()
    {
        _cli.WriteShop();
        _cli.WriteTestProject("Tax.Tests", "Tax");
        _cli.Write("src/Tax/Tax.csproj", "<Project />");
        _cli.Write("tests/Shop.Tests/bin/Shop.dll");
        _cli.Write("tests/Tax.Tests/bin/Tax.dll");
        _cli.Module.Build = request => Result(request, "csharp", [.. Enumerable.Range(request.FirstMutantId, 4).Select(id => Mutant(id))]);
        _cli.Runner.Coverage = () => new CoverageResult([Test("ShopTests.Compares", 1, 2, 3, 4) with { Fingerprint = "f" }], []);
        _cli.Runners["Tax.Tests"] = new FakeRunner { Coverage = () => new CoverageResult([Test("TaxTests.Rates", 5, 6, 7, 8) with { Fingerprint = "g" }], []) };
        _cli.Host = _cli.Host with
        {
            BuildSolution = (_, _, _, _) => Task.FromResult((0, "")),
            BuiltTargetPath = (project, _, _) => Task.FromResult<string?>(CliSandbox.ApplicationOf(project)),
        };
    }

    public void Dispose()
    {
        _stop.Dispose();
        _cli.Dispose();
    }

    private async Task<(int Exit, string Output, string Error)> RunAsync(params string[] args)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        int exit = -1;
        await Should.NotThrowAsync(async () => exit = await CliApp.RunAsync([.. args, "--concurrency", "1", "--reporter", "json"], "mutate", output, error, _cli.Host, _stop.Token));
        return (exit, _cli.Plain(output.ToString()), _cli.Plain(error.ToString()));
    }

    /// <summary>Has the runner stop the run at a mutant, a second after the verdicts before it.</summary>
    private void StopAt(int mutant) => _cli.Runner.Verdict = (id, tests) =>
    {
        if (id == mutant)
        {
            _cli.Time.Advance(TimeSpan.FromSeconds(1));
            _stop.Cancel();
        }

        return new MutantRunResult(MutantStatus.Killed, tests[0], TimeSpan.FromMilliseconds(3));
    };

    private async Task<MutationReport> ReportAsync()
    {
        await using FileStream stream = File.OpenRead(_cli.PathOf(".mutate", "mutate-report.json"));
        return (await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken))!;
    }

    [Theory]
    [InlineData("--project", "src/Shop")]
    [InlineData("--project", "src/Shop", "--project", "src/Tax")]
    public async Task A_stopped_run_reports_its_verdicts_and_the_next_one_goes_on_from_there(params string[] projects)
    {
        StopAt(3);
        Directory.CreateDirectory(_cli.PathOf(".mutate", "work"));
        Func<MtpTestRunnerOptions, ITestRunner> start = _cli.Host.DotnetRunner;
        _cli.Host = _cli.Host with
        {
            DotnetRunner = options =>
            {
                // A real one makes its folder there, and deletes it.
                Directory.CreateDirectory(Path.GetDirectoryName(options.WorkingDirectory)!);
                return start(options);
            },
        };

        (int exit, string output, string error) = await RunAsync(projects);
        MutationReport report = await ReportAsync();
        _cli.Runner.Runs.Clear();
        _cli.Runner.Verdict = (_, tests) => new MutantRunResult(MutantStatus.Killed, tests[0], TimeSpan.FromMilliseconds(3));
        (int next, string nextOutput, _) = await _cli.RunAsync([.. projects, "--concurrency", "1"]);

        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Incomplete),
            () => output.ShouldContain("Stopping. The verdicts so far are kept; ask again to end at once."),
            () => error.ShouldContain("stopped with "),
            () => report.Projects.SelectMany(p => p.Files).SelectMany(f => f.Mutants).Count(m => m.Status == MutantStatus.Killed).ShouldBe(2),
            () => next.ShouldBe(CliApp.Success),
            () => nextOutput.ShouldContain(" 2 reused from earlier runs"),
            () => _cli.Runner.Runs.Select(r => r.Mutant).ShouldNotContain(1),
            () => Directory.Exists(_cli.PathOf(".mutate", "work")).ShouldBeFalse(),
            () => File.Exists(_cli.PathOf(".mutate", OutputLock.FileName)).ShouldBeFalse());
    }

    [Theory]
    [InlineData("--project", "src/Shop")]
    [InlineData("--project", "src/Shop", "--project", "src/Tax")]
    public async Task A_run_without_the_memory_for_one_test_process_says_so(params string[] projects)
    {
        _cli.Runner.Verdict = (id, tests) => id == 2 ? throw new NotEnoughMemoryException("Not enough memory: 10 MB.") : new MutantRunResult(MutantStatus.Killed, tests[0], TimeSpan.Zero);
        (int exit, _, string error) = await RunAsync(projects);
        _cli.Runner.Coverage = () => throw new NotEnoughMemoryException("Not enough memory: 10 MB.");
        (int early, _, string earlyError) = await RunAsync([.. projects, "--force"]);

        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Incomplete),
            () => error.ShouldContain("Not enough memory: 10 MB. stopped with "),
            () => early.ShouldBe(CliApp.Failure),
            () => earlyError.ShouldBe("Not enough memory: 10 MB.\n"));
    }

    [Theory]
    [InlineData("--project", "src/Shop")]
    [InlineData("--project", "src/Shop", "--project", "src/Tax")]
    public async Task A_run_that_is_killed_has_saved_its_verdicts_on_the_way(params string[] projects)
    {
        string cache = _cli.PathOf(".mutate", "mutate-cache.json");
        ResultCache? kept = null;
        _cli.Runner.Verdict = (id, tests) =>
        {
            if (id == 3)
            {
                _cli.Time.Advance(TimeSpan.FromSeconds(10));
                SpinWait.SpinUntil(() => File.Exists(cache) && (kept = ResultCache.LoadAsync(cache, CancellationToken.None).GetAwaiter().GetResult()).Count > 0, TimeSpan.FromSeconds(30));
            }

            return new MutantRunResult(MutantStatus.Killed, tests[0], TimeSpan.FromMilliseconds(3));
        };

        await RunAsync(projects);

        kept.ShouldNotBeNull();
        kept.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Verdicts_still_to_be_checked_are_not_saved_on_the_way()
    {
        IReadOnlyCollection<Mutant>? saved = null;
        Mutant[] mutants = [Mutant(1), Mutant(2), Mutant(3)];

        await Should.NotThrowAsync(() => CliApp.Checkpoint(mutants, judged =>
        {
            saved = judged;
            return (_, _) => Task.CompletedTask;
        })(ResultCache.Empty(), new HashSet<int> { 2 }, TestContext.Current.CancellationToken));

        saved!.Select(m => m.Id).ShouldBe([1, 3]);
    }

    [Fact]
    public async Task Every_test_project_of_a_run_shares_the_same_memory()
    {
        await RunAsync("--project", "src/Shop", "--project", "src/Tax");

        MtpTestRunnerOptions[] options = [.. _cli.RunnerOptions];
        Assert.Multiple(
            () => options.Length.ShouldBe(2),
            () => options[0].Memory.ShouldNotBeNull(),
            () => options[1].Memory.ShouldBeSameAs(options[0].Memory),
            () => options[0].Memory!.Limited.ShouldNotBeNull());
    }

    [Fact]
    public async Task Little_memory_is_told_with_the_number_of_hosts()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        _cli.Host = _cli.Host with
        {
            DotnetRunner = options =>
            {
                options.Memory!.Limited!(2);
                return _cli.Runner;
            },
        };

        (_, string text, _) = await RunAsync("--project", "src/Shop");

        text.ShouldContain("  memory is short: no more than 2 test host(s) at once for now, so the run takes longer\n");
    }

    [Fact]
    public async Task Without_tests_the_projects_a_project_references_are_built_first()
    {
        // Its mutants are compiled against their assemblies.
        List<string> built = [];
        int exitCode = 0;
        _cli.Host = _cli.Host with
        {
            BuildSolution = (path, _, _, _) =>
            {
                built.Add(path);
                return Task.FromResult((exitCode, "no such type"));
            },
        };
        string shop = _cli.Write("src/Shop/Shop.csproj", """<Project><ItemGroup><ProjectReference Include="../Tax/Tax.csproj" /></ItemGroup></Project>""");

        (int one, _, _) = await RunAsync("--project", "src/Shop", "--no-test");
        (int alone, _, _) = await RunAsync("--project", "src/Tax", "--no-test");
        (int several, string output, _) = await RunAsync("--project", "src/Shop", "--project", "src/Tax", "--no-test");
        exitCode = 1;
        (int failed, string failure, _) = await RunAsync("--project", "src/Shop", "--no-test");

        Assert.Multiple(
            () => new[] { one, alone, several, failed }.ShouldAllBe(e => e == CliApp.Success),
            () => built.ShouldBe([shop, _cli.PathOf(".mutate", "projects", "mutated.slnx"), shop]),
            () => output.ShouldContain("building 2 projects"),
            () => failure.ShouldContain("Building Shop.csproj failed; projects that need what did not build cannot be mutated."));
    }
}

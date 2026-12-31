using MutateNet.Core;
using MutateNet.Mtp;

namespace MutateNet.Cli.Tests;

/// <summary>The options a project run and a solution run share.</summary>
public sealed class RunOptionsTests : IDisposable
{
    private readonly CliSandbox _box = new();

    public void Dispose() => _box.Dispose();

    private (CliApp.RunOptions? Options, string? Error) Parse(MutateConfig config, params string[] args)
    {
        CliApp.RunOptions? options = CliApp.ParseRunOptions(CommandLine.Parse(args), config, _box.PathOf("cfg"), out string? error, defaultConcurrency: 7, autoMaxConcurrency: 9, _box.Host);
        Assert.Equal(options is null, error is not null);
        return (options, error);
    }

    private CliApp.RunOptions Valid(MutateConfig config, params string[] args)
    {
        (CliApp.RunOptions? options, string? error) = Parse(config, args);
        Assert.Null(error);
        return options!;
    }

    [Theory]
    [InlineData("--mutator-profile", "loud", "--mutator-profile (\"mutatorProfile\") must be default, strong, all, got 'loud'.")]
    [InlineData("--mutation-level", "loud", "--mutation-level (\"mutationLevel\") must be Basic, Standard, Advanced, Complete, got 'loud'.")]
    [InlineData("--property", "Name", "--property needs name=value, got 'Name'.")]
    [InlineData("--property", "=value", "--property needs name=value, got '=value'.")]
    [InlineData("--reporter", "json,xml", "Unknown reporter 'xml'. Use json, html, markdown, stryker, toon, pdf, github or dashboard.")]
    [InlineData("--property-seed", "1.5", "--property-seed (\"propertySeed\") must be a whole number or random, got '1.5'.")]
    [InlineData("--loop-detection", "Never", "--loop-detection (\"loopDetection\") must be both, hit-limit or timeout, got 'Never'.")]
    [InlineData("--time-budget", "soon", "--time-budget (\"timeBudget\") must be a duration above zero such as 90s, 5m, 1h30m or a number of seconds, got 'soon'.")]
    [InlineData("--test-stages", "0", "--test-stages (\"testStages\") must be at least 1.")]
    [InlineData("--test-stages", "many", "--test-stages (\"testStages\") must be at least 1.")]
    [InlineData("--confirm-runs", "0", "--confirm-runs (\"confirmRuns\") must be at least 1.")]
    [InlineData("--confirm-runs", "-1", "--confirm-runs (\"confirmRuns\") must be at least 1.")]
    [InlineData("--max-mutants", "0", "--max-mutants (\"maxMutants\") must be at least 1.")]
    [InlineData("--concurrency", "0", "--concurrency must be at least 1, --timeout-factor above 0, --timeout-ms and --hit-limit-factor at least 0.")]
    [InlineData("--concurrency", "two", "--concurrency must be at least 1, --timeout-factor above 0, --timeout-ms and --hit-limit-factor at least 0.")]
    [InlineData("--timeout-factor", "0", "--concurrency must be at least 1, --timeout-factor above 0, --timeout-ms and --hit-limit-factor at least 0.")]
    [InlineData("--timeout-factor", "x", "--concurrency must be at least 1, --timeout-factor above 0, --timeout-ms and --hit-limit-factor at least 0.")]
    [InlineData("--timeout-ms", "-1", "--concurrency must be at least 1, --timeout-factor above 0, --timeout-ms and --hit-limit-factor at least 0.")]
    [InlineData("--hit-limit-factor", "-0.5", "--concurrency must be at least 1, --timeout-factor above 0, --timeout-ms and --hit-limit-factor at least 0.")]
    public void A_bad_value_is_named_with_what_it_should_be(string option, string value, string message) =>
        Assert.Equal((null, message), Parse(new MutateConfig(), option, value));

    [Fact]
    public void The_smallest_values_are_accepted()
    {
        SchedulerOptions scheduler = Valid(new MutateConfig(), "--concurrency", "1", "--timeout-factor", "0.1", "--timeout-ms", "0", "--hit-limit-factor", "0", "--max-mutants", "1", "--test-stages", "1", "--confirm-runs", "1").Scheduler;

        Assert.Equal((1, 0.1, TimeSpan.Zero, 0), (scheduler.Concurrency, scheduler.TimeoutFactor, scheduler.TimeoutBase, scheduler.HitLimitFactor));
        Assert.Equal((1, 1, 1), (scheduler.MaxMutants, scheduler.MaxTestStages, scheduler.ConfirmKills));
    }

    [Fact]
    public void A_confirm_runs_below_zero_in_the_config_is_an_error_only_when_kills_are_confirmed()
    {
        Assert.Equal(0, Valid(new MutateConfig { ConfirmRuns = -1 }).Scheduler.ConfirmKills);
        Assert.Equal("--confirm-runs (\"confirmRuns\") must be at least 1.", Parse(new MutateConfig { ConfirmRuns = -1, ConfirmKills = true }).Error);
    }

    [Fact]
    public void A_filter_that_cannot_be_read_names_its_option()
    {
        Assert.False(TestFilter.TryParse("(", out _, out string? reason));

        Assert.Equal($"{reason} (--test-filter, or \"testFilter\" in mutate.json)", Parse(new MutateConfig(), "--test-filter", "(").Error);
        Assert.Equal($"{reason} (--test-filter, or \"testFilter\" in mutate.json)", Parse(new MutateConfig { TestFilter = "(" }).Error);
        Assert.Equal($"{reason} (--architecture-tests, or \"architectureTests\" in mutate.json)", Parse(new MutateConfig(), "--architecture-tests", "(").Error);
        Assert.Equal($"{reason} (--architecture-tests, or \"architectureTests\" in mutate.json)", Parse(new MutateConfig { ArchitectureTests = "(" }).Error);
    }

    [Fact]
    public void Thresholds_out_of_order_name_their_options()
    {
        string? error = Parse(new MutateConfig(), "--threshold-high", "50", "--threshold-low", "70").Error;

        Assert.Equal($"{new MutationThresholds(50, 70, 0).Validate()} (--threshold-high, --threshold-low, --break-at, or \"thresholds\" in mutate.json)", error);
    }

    [Fact]
    public void Profile_and_level_exclude_each_other_on_the_command_line_only()
    {
        Assert.Equal("Give --mutator-profile or --mutation-level, not both.", Parse(new MutateConfig(), "--mutator-profile", "strong", "--mutation-level", "Basic").Error);

        MutationFilter profile = Valid(new MutateConfig { MutationLevel = "Basic" }, "--mutator-profile", "strong").Filter;
        Assert.Equal((MutatorProfile.Strong, null), (profile.Profile, profile.Level));
        Assert.Equal(MutationLevel.Basic, Valid(new MutateConfig { MutatorProfile = "strong" }, "--mutation-level", "Basic").Filter.Level);
        Assert.Equal(MutationLevel.Complete, Valid(new MutateConfig { MutatorProfile = "strong", MutationLevel = "Complete" }).Filter.Level);
    }

    [Fact]
    public void A_config_alone_sets_everything()
    {
        CliApp.RunOptions options = Valid(new MutateConfig
        {
            Output = "out",
            Mutate = ["a/*.cs", "!b.cs"],
            ExcludeMutators = ["x.*"],
            IncludeMutators = ["y.*"],
            KeepEquivalent = true,
            DisableEquivalentFilters = ["equivalent.one"],
            MSBuildProperties = { ["Configuration"] = "Debug" },
            Reporters = ["JSON , stryker", "json"],
            TestFilter = "Name=A",
            ArchitectureTests = "Name=B",
            Concurrency = 3,
            TimeoutFactor = 2,
            TimeoutMs = 100,
            HitLimitFactor = 5,
            MaxMutants = 6,
            TimeBudget = "90s",
            IgnoreStatic = true,
            ConfirmKills = true,
            ConfirmRuns = 4,
            TestStages = 8,
            Thresholds = new ThresholdsConfig { High = 90, Low = 70, Break = 50 },
        });

        Assert.Equal(_box.PathOf("cfg", "out"), options.OutputDirectory);
        Assert.Equal(["a/*.cs"], options.Filter.IncludeFiles);
        Assert.Equal(["b.cs"], options.Filter.ExcludeFiles);
        Assert.Equal(["x.*"], options.Filter.ExcludeMutators);
        Assert.Equal(["y.*"], options.Filter.IncludeMutators);
        Assert.True(options.Filter.KeepEquivalent);
        Assert.Equal(["equivalent.one"], options.Filter.DisabledEquivalentFilters);
        Assert.Equal("Debug", options.Properties["configuration"]);
        Assert.Equal(["json", "stryker"], options.Reporters);
        Assert.Equal(("Name=A", "Name=B"), (options.TestFilter!.Expression, options.ArchitectureTests!.Expression));
        SchedulerOptions scheduler = options.Scheduler;
        Assert.Equal((3, null, 2.0, TimeSpan.FromMilliseconds(100), 5.0), (scheduler.Concurrency, scheduler.MaxConcurrency, scheduler.TimeoutFactor, scheduler.TimeoutBase, scheduler.HitLimitFactor));
        Assert.Equal((6, TimeSpan.FromSeconds(90), true, 4, 8), (scheduler.MaxMutants, scheduler.TimeBudget, scheduler.IgnoreStatic, scheduler.ConfirmKills, scheduler.MaxTestStages));
        Assert.Equal(new MutationThresholds(90, 70, 50), options.Thresholds);
        Assert.True(options.TimeoutGiven);
    }

    [Fact]
    public void The_command_line_replaces_the_config_or_adds_to_it()
    {
        var config = new MutateConfig
        {
            Output = "out",
            Mutate = ["a/*.cs"],
            ExcludeMutators = ["x.*"],
            IncludeMutators = ["y.*"],
            DisableEquivalentFilters = ["equivalent.one"],
            MSBuildProperties = { ["Configuration"] = "Debug", ["Other"] = "1" },
            Reporters = ["stryker"],
            TestFilter = "Name=A",
            ArchitectureTests = "Name=B",
            Concurrency = 3,
            TimeoutFactor = 2,
            TimeoutMs = 100,
            HitLimitFactor = 5,
            MaxMutants = 6,
            TimeBudget = "90s",
            TestStages = 8,
            Thresholds = new ThresholdsConfig { High = 90, Low = 70, Break = 50 },
        };

        CliApp.RunOptions options = Valid(
            config,
            "--output", "here", "--mutate", "c.cs", "--mutate", "!d.cs", "--exclude-mutator", "x2", "--include-mutator", "y2", "--disable-equivalent-filter", "equivalent.two",
            "--property", "configuration=Release", "--property", "Empty=", "--reporter", "toon", "--test-filter", "Name=C", "--architecture-tests", "Name=D",
            "--concurrency", "4", "--timeout-factor", "2.5", "--timeout-ms", "200", "--hit-limit-factor", "6", "--max-mutants", "7", "--time-budget", "2m", "--test-stages", "9",
            "--threshold-high", "91", "--threshold-low", "71", "--break-at", "51", "--keep-equivalent", "--ignore-static", "--confirm-kills");

        Assert.Equal(_box.PathOf("here"), options.OutputDirectory);
        Assert.Equal(["c.cs"], options.Filter.IncludeFiles);
        Assert.Equal(["d.cs"], options.Filter.ExcludeFiles);
        Assert.Equal(["x.*", "x2"], options.Filter.ExcludeMutators);
        Assert.Equal(["y.*", "y2"], options.Filter.IncludeMutators);
        Assert.True(options.Filter.KeepEquivalent);
        Assert.Equal(["equivalent.one", "equivalent.two"], options.Filter.DisabledEquivalentFilters);
        Assert.Equal([("Configuration", "Release"), ("Empty", ""), ("Other", "1")], options.Properties.Select(p => (p.Key, p.Value)).Order());
        Assert.Equal(["toon"], options.Reporters);
        Assert.Equal(("Name=C", "Name=D"), (options.TestFilter!.Expression, options.ArchitectureTests!.Expression));
        SchedulerOptions scheduler = options.Scheduler;
        Assert.Equal((4, null, 2.5, TimeSpan.FromMilliseconds(200), 6.0), (scheduler.Concurrency, scheduler.MaxConcurrency, scheduler.TimeoutFactor, scheduler.TimeoutBase, scheduler.HitLimitFactor));
        Assert.Equal((7, TimeSpan.FromMinutes(2), true, 2, 9), (scheduler.MaxMutants, scheduler.TimeBudget, scheduler.IgnoreStatic, scheduler.ConfirmKills, scheduler.MaxTestStages));
        Assert.Equal(new MutationThresholds(91, 71, 51), options.Thresholds);
    }

    [Fact]
    public void Nothing_given_means_the_defaults()
    {
        CliApp.RunOptions options = Valid(new MutateConfig());

        Assert.Equal(_box.PathOf("cfg", ".mutate"), options.OutputDirectory);
        Assert.Empty(options.Filter.IncludeFiles);
        Assert.Empty(options.Filter.ExcludeFiles);
        Assert.False(options.Filter.KeepEquivalent);
        Assert.Empty(options.Properties);
        Assert.Equal(["json", "html"], options.Reporters);
        Assert.Null(options.TestFilter);
        Assert.Null(options.ArchitectureTests);
        SchedulerOptions scheduler = options.Scheduler;
        Assert.Equal((7, 9, 1.5, TimeSpan.FromSeconds(5), 100.0), (scheduler.Concurrency, scheduler.MaxConcurrency, scheduler.TimeoutFactor, scheduler.TimeoutBase, scheduler.HitLimitFactor));
        Assert.Equal((null, null, false, 0, 3), (scheduler.MaxMutants, scheduler.TimeBudget, scheduler.IgnoreStatic, scheduler.ConfirmKills, scheduler.MaxTestStages));
        Assert.False(options.TimeoutGiven);
    }

    [Theory]
    [InlineData(null, 1000)]
    [InlineData("fsharp", 1000)]
    [InlineData("js", null)]
    [InlineData("python", 1000)]
    [InlineData("wasm", null, 1)]
    [InlineData("native", null, 1)]
    [InlineData("llvm", null, 1)]
    public void A_run_adds_what_it_learned_to_the_schedulers_options(string? component, int? max, int stages = 9)
    {
        CliApp.RunOptions options = CliApp.ParseRunOptions(
            CommandLine.Parse([
                "--timeout-factor", "2.5", "--hit-limit-factor", "6", "--loop-detection", "hit-limit", "--max-mutants", "7", "--time-budget", "2m", "--test-stages", "9",
                "--ignore-static", "--confirm-kills"]),
            new MutateConfig(), _box.Root, out _, defaultConcurrency: 7, autoMaxConcurrency: 1000, _box.Host)!;
        ResultCache cache = ResultCache.Empty();
        var completion = new RunCompletion();
        Func<Mutant, IReadOnlyList<TestCoverage>, bool> inScope = (_, _) => true;

        SchedulerOptions run = options.ForRun(threadedTests: true, cache, inScope, "main", completion, component);

        Assert.Equal((7, max ?? 8, true), (run.Concurrency, run.MaxConcurrency, run.AddWhenIdle));
        Assert.Equal((2.5, TimeSpan.FromSeconds(10), 6.0, LoopDetection.HitLimit), (run.TimeoutFactor, run.TimeoutBase, run.HitLimitFactor, run.LoopDetection));
        Assert.Equal(TimeSpan.FromSeconds(5), run.SecondLookBase);
        Assert.Null(options.ForRun(threadedTests: true, null, null, null, completion, component, browserTests: true).SecondLookBase);
        Assert.Equal((7, TimeSpan.FromMinutes(2), true, 2, stages), (run.MaxMutants, run.TimeBudget, run.IgnoreStatic, run.ConfirmKills, run.MaxTestStages));
        Assert.Equal("Not changed since main, and no earlier result applies.", run.OutOfScopeReason);
        Assert.Same(cache, run.Cache);
        Assert.Same(inScope, run.InScope);
        Assert.Same(completion, run.Completion);
        Assert.Same(options.Scheduler.Timings, run.Timings);
        Assert.NotNull(run.Timings);
        Assert.Equal(TimeSpan.FromSeconds(5), options.ForRun(threadedTests: false, null, null, null, completion, component).TimeoutBase);
    }

    [Fact]
    public void Every_reporter_is_known()
    {
        string[] all = ["json", "html", "markdown", "stryker", "toon", "pdf", "dashboard", "github"];

        Assert.Equal(all, Valid(new MutateConfig(), "--reporter", string.Join(',', all)).Reporters);
    }

    [Fact]
    public void A_reporter_that_is_not_installed_is_an_error()
    {
        _box.Write("components/core", "Add {0}.");

        Assert.Equal("This install of mutate.net has no PDF reporter (component 'reporter-pdf'). Add reporter-pdf.", Parse(new MutateConfig(), "--reporter", "json,pdf").Error);
    }

    [Theory]
    [InlineData("off", "Off")]
    [InlineData("none", "Off")]
    [InlineData("false", "Off")]
    [InlineData("generated", "Generated")]
    [InlineData("gen", "Generated")]
    [InlineData("all", "All")]
    [InlineData("some", null)]
    public void Il_and_bytecode_modes_have_names(string value, string? mode)
    {
        Assert.Equal(mode, CliApp.ParseIlMode(value)?.ToString());
        Assert.Equal(mode, CliApp.ParseBytecodeMode(value)?.ToString());
    }

    [Theory]
    [InlineData(1, 1, 1, 3, 2)]
    [InlineData(5, 5, 2, 15, 10)]
    [InlineData(16, 16, 8, 24, 24)]
    [InlineData(64, 16, 32, 24, 24)]
    public void Hosts_start_per_core_for_dotnet_and_per_two_cores_elsewhere(int processors, int dotnet, int others, int mostDotnet, int mostOthers)
    {
        Assert.Equal(dotnet, CliApp.DefaultConcurrency(csharp: true, processors));
        Assert.Equal(others, CliApp.DefaultConcurrency(csharp: false, processors));
        Assert.Equal(mostDotnet, CliApp.AutoMaxConcurrency(csharp: true, processors));
        Assert.Equal(mostOthers, CliApp.AutoMaxConcurrency(csharp: false, processors));
    }

    [Fact]
    public void Without_a_default_half_the_processors_are_used() =>
        Assert.Equal(4, CliApp.ParseRunOptions(CommandLine.Parse([]), new MutateConfig(), _box.Root, out _, host: _box.Host)!.Scheduler.Concurrency);

    [Fact]
    public void A_property_ends_its_name_at_the_first_equals_sign() =>
        Assert.Equal("b=c", CliApp.ParseRunOptions(CommandLine.Parse(["--property", "A=b=c"]), new MutateConfig(), _box.Root, out _)!.Properties["A"]);

    [Theory]
    [InlineData("--reporter", "json,nope,never", "Unknown reporter 'nope'.")]
    [InlineData("--timeout-ms", "soon", "--concurrency must be at least 1, --timeout-factor above 0, --timeout-ms and")]
    [InlineData("--playwright-timeout-ms", "-1", "--playwright-timeout-ms (\"playwrightTimeoutMs\") must be at least 0.")]
    public void The_first_wrong_value_is_named(string option, string value, string message)
    {
        Assert.Null(CliApp.ParseRunOptions(CommandLine.Parse([option, value]), new MutateConfig(), _box.Root, out string? error));
        Assert.StartsWith(message, error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_mutation_level_on_the_command_line_wins() =>
        Assert.Equal(MutationLevel.Basic, CliApp.ParseRunOptions(CommandLine.Parse(["--mutation-level", "basic"]), new MutateConfig { MutationLevel = "Complete" }, _box.Root, out _)!.Filter.Level);

    [Fact]
    public void Every_library_and_its_mutators_are_named()
    {
        _box.Write("A.Tests/A.Tests.csproj", """<Project><ItemGroup><PackageReference Include="CsCheck" /></ItemGroup></Project>""");
        _box.Write("A.Tests/A.cs", "class A { void T() => Gen.Int.Sample(i => true); }");
        _box.Write("B.Tests/B.Tests.csproj", """<Project><ItemGroup><PackageReference Include="FsCheck" /></ItemGroup></Project>""");
        _box.Write("B.Tests/B.cs", "class B { void T() => Prop.ForAll<int>(i => true); }");
        using var output = new StringWriter();

        CliApp.IncludeTestLibraryMutators(MutationFilter.All, [_box.PathOf("A.Tests", "A.Tests.csproj"), _box.PathOf("B.Tests", "B.Tests.csproj")], new StepReporter(output, verbose: false));

        Assert.StartsWith("CsCheck and FsCheck tests found: added the property.* mutators for ", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Playwright_tests_are_named_apart_from_property_tests()
    {
        _box.Write("A.Tests/A.Tests.csproj", """<Project><ItemGroup><PackageReference Include="CsCheck" /><PackageReference Include="Microsoft.Playwright" /></ItemGroup></Project>""");
        using var output = new StringWriter();
        var steps = new StepReporter(output, verbose: false);
        string[] projects = [_box.PathOf("A.Tests", "A.Tests.csproj")];

        (MutationFilter filter, bool browserTests) = CliApp.IncludeTestLibraryMutators(MutationFilter.All, projects, steps);

        Assert.True(browserTests);
        Assert.Equal(["property.algebra.*", "playwright.page.*", "playwright.server.*"], filter.IncludeMutators);
        Assert.Contains("CsCheck tests found: added the property.* mutators for algebra (--exclude-mutator property.* turns them off).", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("Playwright tests found: added the playwright.* mutators for page, server (--exclude-mutator playwright.* turns them off).", output.ToString(), StringComparison.Ordinal);

        // The Basic level gets no extra mutators and does not say so, but its tests still wait for a browser.
        string said = output.ToString();
        Assert.True(CliApp.IncludeTestLibraryMutators(MutationFilter.All with { Level = MutationLevel.Basic }, projects, steps).BrowserTests);
        output.ToString().ShouldBe(said);
    }

    [Theory]
    [InlineData(null, null, 5.0, 45)]
    [InlineData("2000", null, 2.0, 45)]
    [InlineData("60000", null, 60.0, 75)]
    [InlineData("0", null, null, 45)]
    [InlineData(null, 7000, 7.0, 45)]
    [InlineData("1000", 7000, 1.0, 45)]
    public void A_mutant_has_longer_than_Playwright_waits(string? option, int? config, double? wait, int limit)
    {
        CliApp.RunOptions options = CliApp.ParseRunOptions(CommandLine.Parse(option is null ? [] : ["--playwright-timeout-ms", option]), new MutateConfig { PlaywrightTimeoutMs = config }, _box.Root, out _)!;

        Assert.Equal(wait, options.PlaywrightTimeout?.TotalSeconds);
        Assert.Equal(TimeSpan.FromSeconds(limit), options.TimeoutBase(threadedTests: false, browserTests: true));
        Assert.Equal(TimeSpan.FromSeconds(limit), options.ForRun(true, null, null, null, new RunCompletion(), "csharp", browserTests: true).TimeoutBase);
    }

    [Theory]
    [InlineData(false, null, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public void Tests_are_compiled_ahead_of_time_unless_that_is_turned_off(bool option, bool? config, bool expected) =>
        Assert.Equal(expected, CliApp.ParseRunOptions(CommandLine.Parse(option ? ["--no-precompile"] : []), new MutateConfig { Precompile = config }, _box.Root, out _)!.Precompiler is not null);

    [Theory]
    [InlineData("", null, true)]
    [InlineData("", true, true)]
    [InlineData("", false, false)]
    [InlineData("--no-guards", true, false)]
    [InlineData("--loop-detection hit-limit", null, true)]
    [InlineData("--loop-detection timeout", true, false)]
    [InlineData("--hit-limit-factor 0", true, false)]
    public void Guards_are_added_unless_they_are_off_or_there_is_no_hit_limit(string arguments, bool? config, bool expected) =>
        CliApp.ParseRunOptions(CommandLine.Parse(arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)), new MutateConfig { Guards = config }, _box.Root, out _)!.Guards.ShouldBe(expected);

    [Theory]
    [InlineData(false, null, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public void Code_coverage_is_measured_unless_that_is_turned_off(bool option, bool? config, bool expected) =>
        Assert.Equal(expected, CliApp.ParseRunOptions(CommandLine.Parse(option ? ["--no-code-coverage"] : []), new MutateConfig { CodeCoverage = config }, _box.Root, out _)!.CodeCoverage);

    [Fact]
    public void A_given_limit_also_holds_for_browser_tests() =>
        Assert.Equal(TimeSpan.FromSeconds(3), CliApp.ParseRunOptions(CommandLine.Parse(["--timeout-ms", "3000"]), new MutateConfig(), _box.Root, out _)!.TimeoutBase(threadedTests: false, browserTests: true));

    [Theory]
    [InlineData(PlaywrightTimeoutsResult.Shortened, "A.Tests: Playwright waits 2.5 s by default (--playwright-timeout-ms)")]
    [InlineData(PlaywrightTimeoutsResult.Unsupported, "note: this version of Playwright in A.Tests is not known, so it waits 30 s by default and killed mutants can take that long.")]
    public void How_long_Playwright_waits_is_said(PlaywrightTimeoutsResult result, string line)
    {
        using var output = new StringWriter();
        CliApp.PlaywrightTimeoutPrinter(new StepReporter(output, verbose: true), "/x/A.Tests.dll", TimeSpan.FromSeconds(2.5))(result);
        Assert.Contains(line, output.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.0.0.0-preview2+abc", "1.0.0-preview2")]
    [InlineData("1.2.3.0", "1.2.3")]
    [InlineData("1.2.3.0-rc-1", "1.2.3-rc-1")]
    [InlineData("1.2.3.4", "1.2.3.4")]
    [InlineData("1.2.0", "1.2.0")]
    [InlineData("1.2.3.0+abc", "1.2.3")]
    [InlineData("1.0", "1.0")]
    [InlineData("1.2.3.4-rc.1", "1.2.3.4-rc.1")]
    [InlineData("1.2.3-a.0", "1.2.3-a.0")]
    public void Versions_are_written_as_NuGet_writes_them(string version, string expected) => Assert.Equal(expected, CliApp.NormalizeVersion(version));
}

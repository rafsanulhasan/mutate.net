using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using MutateNet.Core;
using MutateNet.CSharp;

namespace MutateNet.Mtp.Tests;

/// <summary>End to end on tests/fixtures/VsTest: test projects without a Microsoft.Testing.Platform entry point, run in VSTest's own host.</summary>
public sealed class VsTestRunnerTests(VsTestRunnerTests.PricingFixture sample, SampleFixture calculator) : IClassFixture<VsTestRunnerTests.PricingFixture>
{
    public sealed class PricingFixture : IAsyncLifetime
    {
        private readonly string _root = Directory.CreateTempSubdirectory("mutate-vstest-").FullName;

        public string MutatedAssembly { get; private set; } = "";

        public IReadOnlyList<Mutant> Mutants { get; private set; } = [];

        public string TestApplication(string framework) => Path.Combine(_root, framework, $"Pricing.{framework}.Tests.dll");

        public string NewWorkingDirectory() => Directory.CreateDirectory(Path.Combine(_root, "run-" + Guid.NewGuid().ToString("N")[..8])).FullName;

        public async ValueTask InitializeAsync()
        {
            string samples = Path.Combine(SampleFixture.FindRepositoryRoot(), "tests", "fixtures", "VsTest");
            // One at a time: they share the Pricing project.
            foreach (string framework in (string[])["Xunit2", "NUnit", "MSTest"])
            {
                string project = Path.Combine(samples, $"Pricing.{framework}.Tests", $"Pricing.{framework}.Tests.csproj");
                await SampleFixture.RunAsync("dotnet", $"build \"{project}\" -c Release -o \"{Path.Combine(_root, framework)}\" -nologo -v q");
            }

            MutationBuildResult result = await new CSharpLanguageModule().BuildAsync(
                new MutationBuildRequest(Path.Combine(samples, "Pricing", "Pricing.csproj"), Path.Combine(_root, "mutated"), MutationFilter.All),
                CancellationToken.None);
            Assert.Empty(result.Errors);
            MutatedAssembly = result.ArtifactPath!;
            Mutants = result.Mutants;
        }

        public ValueTask DisposeAsync()
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A host may still hold a file for a moment; the temp folder is cleaned up eventually.
            }

            return ValueTask.CompletedTask;
        }
    }

    public static TheoryData<string> Frameworks => ["Xunit2", "NUnit", "MSTest"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private MtpTestRunner NewRunner(string framework, string? filter = null, int concurrency = 1) => new(new MtpTestRunnerOptions
    {
        TestApplicationPath = sample.TestApplication(framework),
        MutatedAssemblyPath = sample.MutatedAssembly,
        MutantCount = sample.Mutants.Count,
        WorkingDirectory = sample.NewWorkingDirectory(),
        Concurrency = concurrency,
        TestFilter = filter is null ? null : TestFilter.Parse(filter),
    });

    private Mutant Find(string original, string replacement) =>
        sample.Mutants.First(m => m.OriginalText == original && m.ReplacementText == replacement);

    private static string[] Covering(CoverageResult coverage, Mutant mutant) =>
        [.. coverage.Tests.Where(t => t.CoveredMutantIds.Contains(mutant.Id)).Select(t => t.TestId)];

    [Theory]
    [MemberData(nameof(Frameworks))]
    public async Task The_coverage_pass_tells_tests_and_data_rows_apart(string framework)
    {
        await using MtpTestRunner runner = NewRunner(framework);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.True(runner.UsesVsTest);
        Assert.Equal(6, coverage.Tests.Count);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed, t.DisplayName));
        Assert.Equal(6, coverage.Tests.Select(t => t.DisplayName).Distinct().Count());
        Assert.All(coverage.Tests, t => Assert.StartsWith("Pricing.Tests.", t.DisplayName, StringComparison.Ordinal));
        // The loop in Steps is reached by its own test only.
        TestCoverage steps = Assert.Single(coverage.Tests, t => t.CoveredMutantIds.Contains(Find("left > 0", "left >= 0").Id));
        Assert.Contains("Steps_counts_tens", steps.DisplayName, StringComparison.Ordinal);
        Assert.Empty(Covering(coverage, sample.Mutants.First(m => m.OriginalText == "a > 3")));
    }

    [Theory]
    [MemberData(nameof(Frameworks))]
    public async Task Killed_and_surviving_mutants_share_one_warm_host(string framework)
    {
        await using MtpTestRunner runner = NewRunner(framework);
        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        Mutant survivor = Find("left > 0", "left >= 0");
        Mutant caught = Find("quantity >= 10", "quantity > 10");

        MutantRunResult survived = await runner.RunMutantAsync(survivor.Id, Covering(coverage, survivor), TimeSpan.FromSeconds(30), Token);
        MutantRunResult killed = await runner.RunMutantAsync(caught.Id, Covering(coverage, caught), TimeSpan.FromSeconds(30), Token);
        // A run that ended early leaves the host ready, and no result of it reaches the next run.
        MutantRunResult again = await runner.RunMutantAsync(survivor.Id, Covering(coverage, survivor), TimeSpan.FromSeconds(30), Token);

        Assert.Equal(MutantStatus.Survived, survived.Status);
        Assert.Equal(MutantStatus.Killed, killed.Status);
        Assert.Contains(killed.KillingTestId, Covering(coverage, caught));
        Assert.Equal(MutantStatus.Survived, again.Status);
        Assert.Equal(1, runner.HostsStarted);
    }

    [Theory]
    [MemberData(nameof(Frameworks))]
    public async Task An_endless_loop_stops_at_its_hit_limit_and_the_host_stays_warm(string framework)
    {
        await using MtpTestRunner runner = NewRunner(framework);
        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        Mutant endless = Find("left > 0", "true");
        Mutant caught = Find("quantity >= 10", "quantity > 10");

        MutantRunResult loop = await runner.RunMutantAsync(endless.Id, Covering(coverage, endless), TimeSpan.FromMinutes(1), freshHost: false, hitLimit: 1000, Token);
        MutantRunResult next = await runner.RunMutantAsync(caught.Id, Covering(coverage, caught), TimeSpan.FromSeconds(30), Token);

        Assert.Equal(MutantStatus.HitLimit, loop.Status);
        Assert.StartsWith("Hit limit reached", loop.Reason, StringComparison.Ordinal);
        Assert.Equal(MutantStatus.Killed, next.Status);
        Assert.Equal(1, runner.HostsStarted);
    }

    [Theory]
    [MemberData(nameof(Frameworks))]
    public async Task A_run_past_its_time_limit_is_a_timeout_and_the_host_is_replaced(string framework)
    {
        await using MtpTestRunner runner = NewRunner(framework);
        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        Mutant endless = Find("left > 0", "true");
        Mutant caught = Find("quantity >= 10", "quantity > 10");

        MutantRunResult loop = await runner.RunMutantAsync(endless.Id, Covering(coverage, endless), TimeSpan.FromMilliseconds(500), Token);
        MutantRunResult next = await runner.RunMutantAsync(caught.Id, Covering(coverage, caught), TimeSpan.FromSeconds(30), Token);

        Assert.Equal(MutantStatus.Timeout, loop.Status);
        Assert.Equal(MutantStatus.Killed, next.Status);
        Assert.Equal(2, runner.HostsStarted);
    }

    [Theory]
    [MemberData(nameof(Frameworks))]
    public async Task A_mutant_in_static_initialization_is_only_seen_by_a_fresh_host(string framework)
    {
        await using MtpTestRunner runner = NewRunner(framework);
        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        Mutant shipping = sample.Mutants.First(m => m.OriginalText == "50 + 25");
        Assert.True(shipping.RunsOncePerProcess);
        string[] all = [.. coverage.Tests.Select(t => t.TestId)];

        MutantRunResult warm = await runner.RunMutantAsync(shipping.Id, all, TimeSpan.FromSeconds(30), freshHost: false, Token);
        MutantRunResult fresh = await runner.RunMutantAsync(shipping.Id, all, TimeSpan.FromSeconds(30), freshHost: true, Token);

        Assert.Equal(MutantStatus.Survived, warm.Status);
        Assert.Equal(MutantStatus.Killed, fresh.Status);
    }

    [Theory]
    [InlineData("Xunit2", "Category=Slow")]
    [InlineData("NUnit", "Category=Slow")]
    [InlineData("MSTest", "TestCategory=Slow")]
    [InlineData("Xunit2", "FullyQualifiedName~Steps")]
    [InlineData("NUnit", "FullyQualifiedName~Steps")]
    [InlineData("MSTest", "FullyQualifiedName~Steps")]
    public async Task A_filter_selects_by_category_and_by_name(string framework, string filter)
    {
        await using MtpTestRunner runner = NewRunner(framework, filter);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.Contains("Steps_counts_tens", Assert.Single(coverage.Tests).DisplayName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hosts_run_side_by_side()
    {
        await using MtpTestRunner runner = NewRunner("Xunit2", concurrency: 3);
        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        Mutant[] covered = [.. sample.Mutants.Where(m => !m.RunsOncePerProcess && Covering(coverage, m).Length > 0)];

        MutantRunResult[] results = await Task.WhenAll(covered.Select(m => runner.RunMutantAsync(m.Id, Covering(coverage, m), TimeSpan.FromSeconds(30), freshHost: false, hitLimit: 10_000, Token)));

        Mutant survivor = Assert.Single(covered.Where((_, i) => results[i].Status == MutantStatus.Survived));
        Assert.Equal("left >= 0", survivor.ReplacementText);
        Assert.All(results, r => Assert.True(r.Status is MutantStatus.Killed or MutantStatus.HitLimit or MutantStatus.Survived, r.Status.ToString()));
    }

    [Fact]
    public async Task A_host_that_dies_fails_its_run()
    {
        ControlPage page = ControlPage.Create(Path.Combine(sample.NewWorkingDirectory(), "host.ctl"), sample.Mutants.Count);
        await using VsTestHost host = await VsTestHost.StartAsync(sample.TestApplication("Xunit2"), page, new ConcurrentDictionary<string, JsonElement>(), null, Token);
        IReadOnlyList<DiscoveredTest> tests = await host.DiscoverAsync(Token);
        using (var process = Process.GetProcessById(host.ProcessId))
        {
            process.Kill();
            await process.WaitForExitAsync(Token);
        }

        await Assert.ThrowsAsync<HostFailedException>(() => host.RunAsync([.. tests.Select(t => t.Id)], stopAtFirstFailure: true, TimeSpan.FromSeconds(30), Token));
    }

    [Fact]
    public void The_filter_of_a_real_NUnit_finds_a_test_with_a_name_of_its_own()
    {
        string folder = sample.NewWorkingDirectory(), library = Path.Combine(folder, NUnitSelection.FileName);
        File.Copy(Path.Combine(Path.GetDirectoryName(sample.TestApplication("NUnit"))!, NUnitSelection.FileName), library);

        bool[] before = Matches();
        bool enabled = NUnitSelection.Enable(folder);
        bool[] after = Matches();

        Assert.Multiple(
            () => enabled.ShouldBeTrue(),
            () => before.ShouldBe([true, false, false]),
            () => after.ShouldBe([true, false, true]));

        // Whether NUnit looks at the method Same for: its own name, another method, and a name that is no method.
        bool[] Matches()
        {
            var context = new AssemblyLoadContext(null, isCollectible: true);
            try
            {
                Type type = context.LoadFromStream(new MemoryStream(File.ReadAllBytes(library))).GetType("NUnit.Framework.Internal.PreFilter", throwOnError: true)!;
                MethodInfo same = typeof(Names).GetMethod(nameof(Names.Same))!;
                string own = typeof(Names).FullName!;
                return [.. ((string[])[$"{own}.Same", $"{own}.Other", $"{own}.ten pieces(10)"]).Select(name =>
                {
                    object filter = Activator.CreateInstance(type, nonPublic: true)!;
                    type.GetMethod("Add", [typeof(string)])!.Invoke(filter, [name]);
                    return (bool)type.GetMethod("IsMatch", [typeof(Type), typeof(MethodInfo)])!.Invoke(filter, [typeof(Names), same])!;
                })];
            }
            finally
            {
                context.Unload();
            }
        }
    }

    private static class Names
    {
        public static void Same()
        {
        }

        public static void Other()
        {
        }
    }

    [Fact]
    public void Only_projects_without_their_own_entry_point_are_VSTest_projects()
    {
        Assert.All(Frameworks, f => Assert.True(VsTestHost.IsVsTestProject(sample.TestApplication(f))));
        Assert.False(VsTestHost.IsVsTestProject(calculator.TestApplication));
    }

    [Theory]
    [InlineData("Shop.Tests.CartTests.Adds", "Adds", "Shop.Tests.CartTests", "Adds", "Shop.Tests.CartTests.Adds")]
    [InlineData("Shop.Tests.CartTests.Adds(1.5,\"a.b\")", "Adds(1.5,\"a.b\")", "Shop.Tests.CartTests", "Adds", "Shop.Tests.CartTests.Adds(1.5,\"a.b\")")]
    [InlineData("Shop.Tests.CartTests.Adds", "Shop.Tests.CartTests.Adds(x: 1)", "Shop.Tests.CartTests", "Adds", "Shop.Tests.CartTests.Adds(x: 1)")]
    [InlineData("Adds", "Adds", null, null, "Adds")]
    public void A_test_case_gives_class_method_and_a_name_for_reports(string fullName, string displayName, string? type, string? method, string reportName)
    {
        string json = JsonSerializer.Serialize(new { Id = "1", FullyQualifiedName = fullName, DisplayName = displayName, CodeFilePath = (string?)null, LineNumber = -1 });
        using var testCase = JsonDocument.Parse(json);

        DiscoveredTest test = VsTestHost.ReadTest(testCase.RootElement);

        Assert.Equal(type, test.ClassName);
        Assert.Equal(method, test.MethodName);
        Assert.Equal(reportName, test.ReportName);
    }

    [Theory]
    [InlineData("NUnit.Explicit", "true", true)]
    [InlineData("XunitTestCaseExplicit", "\"True\"", true)]
    [InlineData("NUnit.Explicit", "false", false)]
    [InlineData("NUnit.Seed", "true", false)]
    public void Explicit_tests_are_recognized(string property, string value, bool expected)
    {
        using var testCase = JsonDocument.Parse($$"""{"Properties":[{"Key":{"Id":"{{property}}"},"Value":{{value}}}]}""");

        Assert.Equal(expected, VsTestHost.IsExplicit(testCase.RootElement));
    }
}

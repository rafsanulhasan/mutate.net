using MutateNet.Core;
using MutateNet.CSharp;

namespace MutateNet.Mtp.Tests;

/// <summary>End to end on tests/fixtures/TUnit: what TUnit does differently from the other frameworks on Microsoft.Testing.Platform.</summary>
public sealed class TUnitRunnerTests(TUnitRunnerTests.OrdersFixture sample) : IClassFixture<TUnitRunnerTests.OrdersFixture>
{
    public sealed class OrdersFixture : IAsyncLifetime
    {
        private readonly string _root = Directory.CreateTempSubdirectory("mutate-tunit-").FullName;

        public string TestApplication => Path.Combine(_root, "tests-bin", "Orders.Tests.dll");

        public string MutatedAssembly { get; private set; } = "";

        public IReadOnlyList<Mutant> Mutants { get; private set; } = [];

        public string NewWorkingDirectory() => Directory.CreateDirectory(Path.Combine(_root, "run-" + Guid.NewGuid().ToString("N")[..8])).FullName;

        public async ValueTask InitializeAsync()
        {
            string samples = Path.Combine(SampleFixture.FindRepositoryRoot(), "tests", "fixtures", "TUnit");
            await SampleFixture.RunAsync("dotnet", $"build \"{Path.Combine(samples, "Orders.Tests", "Orders.Tests.csproj")}\" -c Release -o \"{Path.GetDirectoryName(TestApplication)}\" -nologo -v q");
            MutationBuildResult result = await new CSharpLanguageModule().BuildAsync(
                new MutationBuildRequest(Path.Combine(samples, "Orders", "Orders.csproj"), Path.Combine(_root, "mutated"), MutationFilter.All),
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

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private MtpTestRunner NewRunner(string? filter = null, string? workingDirectory = null) => new(new MtpTestRunnerOptions
    {
        TestApplicationPath = sample.TestApplication,
        MutatedAssemblyPath = sample.MutatedAssembly,
        MutantCount = sample.Mutants.Count,
        WorkingDirectory = workingDirectory ?? sample.NewWorkingDirectory(),
        Concurrency = 1,
        TestFilter = filter is null ? null : TestFilter.Parse(filter),
    });

    private Mutant Find(string original, string replacement) =>
        sample.Mutants.First(m => m.OriginalText == original && m.ReplacementText == replacement);

    private static string[] Covering(CoverageResult coverage, Mutant mutant) =>
        [.. coverage.Tests.Where(t => t.CoveredMutantIds.Contains(mutant.Id)).Select(t => t.TestId)];

    [Fact]
    public async Task Explicit_tests_are_left_out_and_every_other_test_has_its_own_name()
    {
        await using MtpTestRunner runner = NewRunner();

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.False(runner.UsesVsTest);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed, t.DisplayName));
        Assert.Equal(
            [
                "Orders.Tests.BasketTests(Prices).A_negative_price_is_refused",
                "Orders.Tests.BasketTests(Prices).Taxes_are_added",
                "Orders.Tests.BasketTests(Prices).Total_is_the_same_later",
                "Orders.Tests.BasketTests(Prices).Total_is_the_same_later #2",
                "Orders.Tests.BasketTests(Prices).Total_takes_the_rebate_off",
                "Orders.Tests.CheckoutTests.Fills_the_basket",
                "Orders.Tests.CheckoutTests.Pays_the_total",
                "Orders.Tests.ShippingTests.Free_from_seventy_five",
                "Orders.Tests.ShippingTests.Parcels_hold_ten_items",
                "Orders.Tests.ShippingTests.Percent_by_quantity(1, 0)",
                "Orders.Tests.ShippingTests.Percent_by_quantity(10, 5)",
                "Orders.Tests.ShippingTests.Percent_by_quantity(100, 20)",
                "Orders.Tests.ShippingTests.Weight_by_items(2, 100, 200)",
                "Orders.Tests.ShippingTests.Weight_by_items(3, 5, 15)",
            ],
            coverage.Tests.Select(t => t.DisplayName).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Category=Slow", "Parcels_hold_ten_items")]
    [InlineData("FullyQualifiedName=Orders.Tests.BasketTests.Total_takes_the_rebate_off", "Total_takes_the_rebate_off")]
    [InlineData("ClassName=Orders.Tests.BasketTests&Name~negative", "A_negative_price_is_refused")]
    public async Task A_filter_selects_by_category_class_and_name(string filter, string expected)
    {
        await using MtpTestRunner runner = NewRunner(filter);

        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);

        Assert.EndsWith(expected, Assert.Single(coverage.Tests).DisplayName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Killed_surviving_and_endless_mutants_share_one_warm_host()
    {
        await using MtpTestRunner runner = NewRunner();
        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        Mutant survivor = Find("left > 0", "left >= 0");
        Mutant caught = Find("quantity >= 10", "quantity > 10");
        Mutant endless = Find("left > 0", "true");

        MutantRunResult killed = await runner.RunMutantAsync(caught.Id, Covering(coverage, caught), TimeSpan.FromSeconds(30), Token);
        // The kill cancelled its request; the host must take the next one as if nothing happened.
        MutantRunResult survived = await runner.RunMutantAsync(survivor.Id, Covering(coverage, survivor), TimeSpan.FromSeconds(30), Token);
        MutantRunResult loop = await runner.RunMutantAsync(endless.Id, Covering(coverage, endless), TimeSpan.FromMinutes(1), freshHost: false, hitLimit: 1000, Token);
        MutantRunResult again = await runner.RunMutantAsync(survivor.Id, Covering(coverage, survivor), TimeSpan.FromSeconds(30), Token);

        Assert.Equal(MutantStatus.Killed, killed.Status);
        Assert.Contains(killed.KillingTestId, Covering(coverage, caught));
        Assert.Equal(MutantStatus.Survived, survived.Status);
        Assert.Equal(MutantStatus.HitLimit, loop.Status);
        Assert.Equal(MutantStatus.Survived, again.Status);
        Assert.Equal(1, runner.HostsStarted);
    }

    [Fact]
    public async Task A_mutant_that_fails_only_the_test_depended_on_is_killed()
    {
        // The filter leaves Fills_the_basket out, but TUnit runs it before Pays_the_total, and skips that when it fails.
        await using MtpTestRunner runner = NewRunner("Name=Pays_the_total");
        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        TestCoverage pays = Assert.Single(coverage.Tests);
        Mutant refused = Find("price < 0", "true");

        MutantRunResult result = await runner.RunMutantAsync(refused.Id, [pays.TestId], TimeSpan.FromSeconds(30), freshHost: true, Token);

        Assert.True(pays.Passed);
        Assert.Contains(refused.Id, pays.CoveredMutantIds);
        Assert.Equal(MutantStatus.Killed, result.Status);
        Assert.Equal(pays.TestId, result.KillingTestId);
    }

    [Fact]
    public async Task No_reports_are_written_for_the_runs_of_a_host()
    {
        string directory = sample.NewWorkingDirectory();
        await using MtpTestRunner runner = NewRunner(workingDirectory: directory);

        await runner.RunCoveragePassAsync(Token);

        // Not Microsoft.Testing.Extensions.TrxReport.dll, which Windows would find too when case is ignored.
        var files = new EnumerationOptions { RecurseSubdirectories = true, MatchCasing = MatchCasing.CaseSensitive };
        Assert.Empty(Directory.EnumerateFiles(directory, "*report*", files));
    }

    [Fact]
    public async Task A_request_does_not_wait_for_delayed_acknowledgements()
    {
        await using MtpTestRunner runner = NewRunner();
        CoverageResult coverage = await runner.RunCoveragePassAsync(Token);
        Mutant survivor = Find("left > 0", "left >= 0");
        TimeSpan fastest = TimeSpan.MaxValue;
        for (int i = 0; i < 20; i++)
        {
            MutantRunResult result = await runner.RunMutantAsync(survivor.Id, Covering(coverage, survivor), TimeSpan.FromSeconds(30), Token);
            fastest = result.Duration < fastest ? result.Duration : fastest;
        }

        // Linux delays an acknowledgement by at least 40 ms. The fastest run counts, so a busy machine does not matter.
        Assert.True(fastest < TimeSpan.FromMilliseconds(35), $"The fastest of 20 runs took {fastest.TotalMilliseconds:0} ms.");
    }

    [Fact]
    public void Tests_with_the_same_report_name_are_numbered()
    {
        DiscoveredTest[] tests = [new("1", "Adds"), new("2", "Adds"), new("3", "Takes"), new("4", "Adds")];

        Assert.Equal(["Adds", "Adds #2", "Takes", "Adds #3"], DiscoveredTest.WithUniqueReportNames(tests).Select(t => t.ReportName));
    }
}

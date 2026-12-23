using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// End to end on tests/fixtures/Architecture: NetArchTest and ArchUnitNET rules on Microsoft.Testing.Platform, NetArchTest and
/// plain reflection on VSTest. One of the rules covers nothing, and one breaks as soon as the assembly holds a type more.
/// </summary>
public sealed class ArchitectureRunTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-architecture-").FullName;

    public ArchitectureRunTests() => SolutionSample.CopySample(_root, "Architecture");

    public void Dispose() => Mtp.TestSandbox.TryDeleteDirectory(_root);

    private string Sample(params string[] parts) => Path.Combine([_root, "Architecture", .. parts]);

    private async Task<(Mutant[] Mutants, string Output)> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        string outputDirectory = Path.Combine(_root, "out");
        int exit = await CliApp.RunAsync(["run", "--output", outputDirectory, "--concurrency", "2", "-r", "json", .. args], "dotnet mutate", output, error, TestContext.Current.CancellationToken);
        Assert.True(exit == CliApp.Success, output.ToString() + error);
        await using FileStream stream = File.OpenRead(Path.Combine(outputDirectory, "mutate-report.json"));
        MutationReport report = (await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken))!;
        return ([.. report.Projects.SelectMany(p => p.Files).SelectMany(f => f.Mutants)], output.ToString());
    }

    private static Mutant Find(Mutant[] mutants, string id, string description) =>
        Assert.Single(mutants, m => m.MutatorId == id && m.Description.StartsWith(description, StringComparison.Ordinal));

    [Fact]
    public async Task Rules_kill_the_mutants_that_break_them_and_an_empty_rule_kills_none()
    {
        (Mutant[] mutants, _) = await RunAsync(
            "--project", Sample("Shop", "Shop.csproj"), "--test-project", Sample("Shop.Tests", "Shop.Tests.csproj"), "--mutator-profile", "strong");

        Assert.EndsWith("Handlers_are_sealed", Find(mutants, "arch.unseal", "Shop.Application.Handlers.").KillingTest, StringComparison.Ordinal);
        Assert.All(mutants.Where(m => m.MutatorId == "arch.reverse-dependency" && m.FilePath.StartsWith("Domain/", StringComparison.Ordinal)),
            m => Assert.EndsWith("Domain_depends_on_no_other_layer", m.KillingTest, StringComparison.Ordinal));
        // ArchUnitNET.
        Assert.EndsWith("Types_in_the_handlers_namespace_are_named_Handler", Find(mutants, "arch.drop-suffix", "Shop.Application.Handlers.").KillingTest, StringComparison.Ordinal);
        Assert.EndsWith("Handlers_live_in_the_handlers_namespace", Find(mutants, "arch.move-namespace", "Shop.Application.Handlers.").KillingTest, StringComparison.Ordinal);
        Assert.EndsWith("The_api_does_not_use_the_infrastructure", Find(mutants, "arch.peer-dependency", "Shop.Api.").KillingTest, StringComparison.Ordinal);
        // The rule that repositories are internal looks in a namespace that does not exist.
        Assert.Equal(MutantStatus.Survived, Find(mutants, "arch.make-public", "Shop.Infrastructure.").Status);
        // The ordinary tests still judge the ordinary mutants.
        Assert.Contains(mutants, m => m.Origin is null && m.KillingTest?.Contains("OrderTests", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(mutants, m => m.Status is MutantStatus.RuntimeError or MutantStatus.Timeout or MutantStatus.Pending);
    }

    [Fact]
    public async Task A_solution_run_uses_every_test_project_and_reuses_verdicts()
    {
        string[] args = ["--solution", Sample("Shop.slnx"), "--architecture-tests", "Name~Reflection"];
        (Mutant[] mutants, string output) = await RunAsync(args);

        Assert.Contains("Architecture tests in Shop.Tests, Shop.Rules.Tests", output, StringComparison.Ordinal);
        // NUnit on VSTest: a NetArchTest rule, and one only --architecture-tests says is an architecture test.
        Assert.EndsWith("Infrastructure_is_internal_but_for_its_entry_point", Find(mutants, "arch.make-public", "Shop.Infrastructure.").KillingTest, StringComparison.Ordinal);
        Assert.EndsWith("Reflection_finds_only_sealed_domain_types", Find(mutants, "arch.unseal", "Shop.Domain.").KillingTest, StringComparison.Ordinal);
        Assert.Equal(MutantStatus.Survived, Find(mutants, "arch.sibling-dependency", "Shop.Shipping.Parcel uses").Status);

        (Mutant[] again, _) = await RunAsync(args);
        Assert.All(again.Where(m => m.Origin == "architecture"), m => Assert.True(m.Reused));
        Assert.Equal(mutants.Select(m => (m.Key, m.Status)), again.Select(m => (m.Key, m.Status)));
    }

    [Fact]
    public async Task Without_arch_mutators_the_architecture_tests_are_left_out()
    {
        (Mutant[] mutants, string output) = await RunAsync(
            "--project", Sample("Shop", "Shop.csproj"), "--test-project", Sample("Shop.Tests", "Shop.Tests.csproj"), "--exclude-mutator", "arch.*");

        Assert.DoesNotContain(mutants, m => m.Origin == "architecture");
        Assert.Contains("left out", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("System.TypeLoadException : Could not load type", true)]
    [InlineData("Assert.True() Failure", false)]
    [InlineData(null, false)]
    public void A_failure_to_load_the_changed_assembly_is_no_kill(string? message, bool expected) =>
        Assert.Equal(expected, Mtp.ArchitectureTestRunner.IsLoadFailure(message));
}

using MutateNet.Core;
using MutateNet.CSharp;

namespace MutateNet.Mtp.Tests;

/// <summary>tests/fixtures/PropertyBased: FsCheck and CsCheck tests of every kind get the same inputs, and so the same verdicts, in every run.</summary>
public sealed class PropertyTestInputsTests(PropertyTestInputsTests.Fixture sample) : IClassFixture<PropertyTestInputsTests.Fixture>
{
    public sealed class Fixture : IAsyncLifetime
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("mutate-mtp-property-").FullName;

        public IReadOnlyList<Mutant> Mutants { get; private set; } = [];

        private string MutatedAssembly { get; set; } = "";

        public async ValueTask InitializeAsync()
        {
            string samples = Path.Combine(SampleFixture.FindRepositoryRoot(), "tests", "fixtures", "PropertyBased");
            foreach (string library in (string[])["CsCheck", "FsCheck"])
            {
                await SampleFixture.RunAsync("dotnet", $"build \"{Path.Combine(samples, $"Ledger.{library}.Tests", $"Ledger.{library}.Tests.csproj")}\" -c Release -o \"{Path.Combine(Root, library)}\" -nologo -v q");
            }

            MutationBuildResult build = await new CSharpLanguageModule().BuildAsync(
                new MutationBuildRequest(Path.Combine(samples, "Ledger", "Ledger.csproj"), Path.Combine(Root, "mutated"), MutationFilter.All with { IncludeMutators = ["property.*"] }),
                CancellationToken.None);
            Assert.Empty(build.Errors);
            MutatedAssembly = build.ArtifactPath!;
            Mutants = build.Mutants;
        }

        public MtpTestRunner NewRunner(string library, int concurrency, long? seed = 0, Action<PropertyTestInputsResult>? result = null) => new(new MtpTestRunnerOptions
        {
            TestApplicationPath = Path.Combine(Root, library, $"Ledger.{library}.Tests.dll"),
            MutatedAssemblyPath = MutatedAssembly,
            MutantCount = Mutants.Count,
            WorkingDirectory = Path.Combine(Root, "work-" + Guid.NewGuid().ToString("N")[..8]),
            Concurrency = concurrency,
            PropertySeed = seed,
            PropertyInputsFixed = result,
        });

        public ValueTask DisposeAsync()
        {
            TestSandbox.TryDeleteDirectory(Root);
            return ValueTask.CompletedTask;
        }
    }

    [Theory]
    [InlineData("CsCheck", "algebra.reverse-compare,algebra.swap-operands,equality.identity-hash,equality.ignore-member,equality.reference-equals,metamorphic.swap-statements,parallel.check-then-act,parallel.interlocked-to-plain,parallel.remove-lock,performance.slow-down,regression.remove-rounding,regression.single-precision,specification.wrong-state,stateful.keep-first-value,stateful.other-end")]
    [InlineData("FsCheck", "algebra.reverse-compare,algebra.swap-operands,equality.identity-hash,equality.ignore-member,equality.reference-equals,metamorphic.swap-statements,parallel.check-then-act,parallel.interlocked-to-plain,parallel.remove-lock,stateful.other-end")]
    public async Task Property_mutants_get_the_same_verdict_in_every_run(string library, string killed)
    {
        (string[] first, string[] kills) = await VerdictsAsync(library, concurrency: 1);
        (string[] second, _) = await VerdictsAsync(library, concurrency: 2);

        Assert.Equal(first, second);
        Assert.Equal(killed.Split(','), kills);
    }

    private async Task<(string[] Verdicts, string[] Kills)> VerdictsAsync(string library, int concurrency)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using MtpTestRunner runner = sample.NewRunner(library, concurrency);
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed, t.DisplayName));

        Mutant[] mutants = [.. sample.Mutants.Where(m => m.MutatorId.StartsWith("property.", StringComparison.Ordinal))];
        var results = new MutantStatus[mutants.Length];
        await Parallel.ForAsync(0, mutants.Length, new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = token }, async (i, cancel) =>
        {
            string[] tests = [.. coverage.Tests.Where(t => t.CoveredMutantIds.Contains(mutants[i].Id)).Select(t => t.TestId)];
            results[i] = tests.Length == 0
                ? MutantStatus.NoCoverage
                : (await runner.RunMutantAsync(mutants[i].Id, tests, TimeSpan.FromSeconds(60), cancel)).Status;
        });
        return (
            [.. mutants.Select((m, i) => $"{m.Id} {m.MutatorId}: {results[i]}")],
            [.. mutants.Where((_, i) => results[i] == MutantStatus.Killed).Select(m => m.MutatorId["property.".Length..]).Distinct().Order(StringComparer.Ordinal)]);
    }

    [Theory]
    [InlineData("CsCheck")]
    [InlineData("FsCheck")]
    public async Task Only_the_sandbox_copy_of_the_library_changes(string library)
    {
        string original = Path.Combine(sample.Root, library, library + ".dll");
        byte[] before = await File.ReadAllBytesAsync(original, TestContext.Current.CancellationToken);
        PropertyTestInputsResult? reported = null;

        await using MtpTestRunner runner = sample.NewRunner(library, 1, result: r => reported = r);
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Equal([library], reported!.Fixed);
        Assert.Empty(reported.Unsupported);
        Assert.Equal(before, await File.ReadAllBytesAsync(original, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_random_seed_leaves_the_library_alone()
    {
        PropertyTestInputsResult? reported = null;

        await using MtpTestRunner runner = sample.NewRunner("FsCheck", 1, seed: null, result: r => reported = r);
        await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken);

        Assert.Null(reported);
    }

    [Fact]
    public void A_library_whose_code_is_not_as_expected_is_named_and_left_as_it_is()
    {
        string directory = Directory.CreateDirectory(Path.Combine(sample.Root, "unknown")).FullName;
        string library = Path.Combine(directory, "CsCheck.dll");
        File.Copy(typeof(Mutant).Assembly.Location, library, overwrite: true);
        File.WriteAllText(Path.Combine(directory, "FsCheck.dll"), "not an assembly");
        byte[] before = File.ReadAllBytes(library);

        PropertyTestInputsResult result = PropertyTestInputs.Fix(directory, seed: 0);

        Assert.Empty(result.Fixed);
        Assert.Equal(["CsCheck", "FsCheck"], result.Unsupported);
        Assert.Equal(before, File.ReadAllBytes(library));
    }
}

using MutateNet.Core;

namespace MutateNet.Wasm.Tests;

/// <summary>
/// End to end on tests/fixtures/wasm-calculator, a C program compiled to WebAssembly (its README says how). Skipped when
/// the engine is not built.
/// </summary>
public sealed class WasmModuleTests : IDisposable
{
    private readonly string _output = Directory.CreateTempSubdirectory("mutate-wasm-").FullName;

    public void Dispose() => Directory.Delete(_output, recursive: true);

    private static string Fixture()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
            {
                return Path.Combine(directory.FullName, "tests", "fixtures", "wasm-calculator", "calculator.wasm");
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }

    private async Task<(WasmTestRunner Runner, IReadOnlyList<Mutant> Mutants)> BuildAsync()
    {
        WasmEngine engine;
        try
        {
            engine = WasmEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        var module = new WasmLanguageModule(engine, [Fixture()]);
        MutationBuildResult result = await module.BuildAsync(new MutationBuildRequest(Fixture(), _output, MutationFilter.All), TestContext.Current.CancellationToken);
        Assert.Empty(result.Errors);
        return (new WasmTestRunner(new WasmTestRunnerOptions
        {
            Engine = engine,
            Modules = module.Modules,
            MutatedModules = module.MutatedModules,
            ProjectDirectory = Path.GetDirectoryName(Fixture())!,
            Concurrency = 2,
        }), result.Mutants);
    }

    [Fact]
    public async Task Mutants_are_the_operators_of_the_source()
    {
        (WasmTestRunner runner, IReadOnlyList<Mutant> mutants) = await BuildAsync();
        await using WasmTestRunner _ = runner;

        string[] source = await File.ReadAllLinesAsync(Path.Combine(Path.GetDirectoryName(Fixture())!, "src", "calculator.c"), TestContext.Current.CancellationToken);
        Assert.All(mutants, m =>
        {
            Assert.Equal("src/calculator.c", m.FilePath);
            Assert.Equal(m.OriginalText, source[m.Location.StartLine - 1][(m.Location.StartColumn - 1)..(m.Location.EndColumn - 1)]);
        });
        Assert.Equal(mutants.Count, mutants.Select(m => m.Key).Distinct().Count());
        // Line 4 is amount * percent / 100; line 5 is fee < 5 ? 5 : fee.
        Assert.Equal(["wasm.arith.div-to-mul", "wasm.arith.mul-to-div"], mutants.Where(m => m.Location.StartLine == 4 && m.MutatorId.StartsWith("wasm.arith.", StringComparison.Ordinal)).Select(m => m.MutatorId).Order());
        Assert.Equal(["wasm.compare.lt-to-ge", "wasm.compare.lt-to-le"], mutants.Where(m => m.Location.StartLine == 5 && m.OriginalText == "<").Select(m => m.MutatorId).Order());
    }

    [Fact]
    public async Task Mutants_run_in_the_embedded_runtime()
    {
        (WasmTestRunner runner, IReadOnlyList<Mutant> mutants) = await BuildAsync();
        await using WasmTestRunner _ = runner;
        CancellationToken token = TestContext.Current.CancellationToken;

        TestCoverage test = Assert.Single((await runner.RunCoveragePassAsync(token)).Tests);
        Assert.Equal(("0:main", "calculator > main", true), (test.TestId, test.DisplayName, test.Passed));
        Assert.Equal(mutants.Select(m => m.Id), test.CoveredMutantIds.Order());

        async Task<MutantRunResult> RunAsync(string mutator, int line, int hitLimit, int seconds = 30) => await runner.RunMutantAsync(
            mutants.First(m => m.MutatorId == mutator && m.Location.StartLine == line).Id, [test.TestId], TimeSpan.FromSeconds(seconds), false, hitLimit, token);

        Assert.Equal((MutantStatus.Killed, "0:main"), ((await RunAsync("wasm.compare.lt-to-ge", 5, 1000)).Status, "0:main"));
        Assert.Equal(MutantStatus.Survived, (await RunAsync("wasm.compare.lt-to-le", 5, 1000)).Status);

        // i++ as i--: the loop goes on until i is below the smallest number there is.
        Assert.Equal(MutantStatus.HitLimit, (await RunAsync("wasm.arith.add-to-sub", 10, 1000)).Status);
        MutantRunResult unlimited = await RunAsync("wasm.arith.add-to-sub", 10, 0, seconds: 1);
        Assert.Equal(MutantStatus.Timeout, unlimited.Status);
        Assert.InRange(unlimited.Duration, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10));
    }
}

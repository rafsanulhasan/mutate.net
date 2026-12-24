using System.Runtime.InteropServices;
using MutateNet.Core;

namespace MutateNet.Compiled.Tests;

/// <summary>
/// End to end on tests/fixtures/compiled-calculator, a C program compiled to WebAssembly and to machine code (its README
/// says how). Skipped when the engine is not built.
/// </summary>
public sealed class CompiledModuleTests : IDisposable
{
    private readonly string _output = Directory.CreateTempSubdirectory("mutate-wasm-").FullName;

    public void Dispose() => Directory.Delete(_output, recursive: true);

    private static string Fixture(CompiledKind kind)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
            {
                return Path.Combine(directory.FullName, "tests", "fixtures", "compiled-calculator", kind == CompiledKind.Wasm ? "calculator.wasm" : "calculator");
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }

    private async Task<(CompiledTestRunner Runner, IReadOnlyList<Mutant> Mutants)> BuildAsync(CompiledKind kind)
    {
        Assert.SkipUnless(kind == CompiledKind.Wasm || (OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.X64), "The program is for Linux x64.");
        CompiledEngine engine;
        try
        {
            engine = CompiledEngine.Locate(kind);
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        var module = new CompiledLanguageModule(engine, [Fixture(kind)]);
        MutationBuildResult result = await module.BuildAsync(new MutationBuildRequest(Fixture(kind), _output, MutationFilter.All), TestContext.Current.CancellationToken);
        Assert.Empty(result.Errors);
        return (new CompiledTestRunner(new CompiledTestRunnerOptions
        {
            Engine = engine,
            Modules = module.Modules,
            MutatedModules = module.MutatedModules,
            ProjectDirectory = Path.GetDirectoryName(Fixture(kind))!,
            Concurrency = 2,
        }), result.Mutants);
    }

    [Theory]
    [InlineData("wasm", "mul-to-div")]
    [InlineData("native", "mul-to-add")]
    public async Task Mutants_are_the_operators_of_the_source(string component, string product)
    {
        CompiledKind kind = CompiledKind.All.Single(k => k.Component == component);
        (CompiledTestRunner runner, IReadOnlyList<Mutant> mutants) = await BuildAsync(kind);
        await using CompiledTestRunner _ = runner;

        string[] source = await File.ReadAllLinesAsync(Path.Combine(Path.GetDirectoryName(Fixture(kind))!, "src", "calculator.c"), TestContext.Current.CancellationToken);
        Assert.All(mutants, m =>
        {
            Assert.Equal("src/calculator.c", m.FilePath);
            Assert.Equal(m.OriginalText, source[m.Location.StartLine - 1][(m.Location.StartColumn - 1)..(m.Location.EndColumn - 1)]);
        });
        Assert.Equal(mutants.Count, mutants.Select(m => m.Key).Distinct().Count());
        // Line 4 is amount * percent / 100; line 5 is fee < 5 ? 5 : fee.
        Assert.Contains($"{component}.arith.{product}", mutants.Where(m => m.Location.StartLine == 4).Select(m => m.MutatorId));
        Assert.Equal([$"{component}.compare.lt-to-ge", $"{component}.compare.lt-to-le"], mutants.Where(m => m.Location.StartLine == 5 && m.OriginalText == "<").Select(m => m.MutatorId).Order());
    }

    [Fact]
    public async Task WebAssembly_mutants_run_in_the_embedded_runtime()
    {
        CompiledKind kind = CompiledKind.Wasm;
        (CompiledTestRunner runner, IReadOnlyList<Mutant> mutants) = await BuildAsync(kind);
        await using CompiledTestRunner _ = runner;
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

    [Fact]
    public async Task Machine_code_mutants_run_without_a_copy_of_the_program()
    {
        byte[] before = await File.ReadAllBytesAsync(Fixture(CompiledKind.Native), TestContext.Current.CancellationToken);
        (CompiledTestRunner runner, IReadOnlyList<Mutant> mutants) = await BuildAsync(CompiledKind.Native);
        await using CompiledTestRunner _ = runner;
        CancellationToken token = TestContext.Current.CancellationToken;

        TestCoverage test = Assert.Single((await runner.RunCoveragePassAsync(token)).Tests);
        Assert.Equal(("0:main", "calculator > main", true), (test.TestId, test.DisplayName, test.Passed));
        Assert.Equal(mutants.Select(m => m.Id), test.CoveredMutantIds.Order());

        async Task<MutantStatus> RunAsync(string mutator, int line, int seconds = 30) => (await runner.RunMutantAsync(
            mutants.First(m => m.MutatorId == mutator && m.Location.StartLine == line).Id, [test.TestId], TimeSpan.FromSeconds(seconds), false, 1000, token)).Status;

        Assert.Equal(MutantStatus.Killed, await RunAsync("native.compare.lt-to-ge", 5));
        Assert.Equal(MutantStatus.Survived, await RunAsync("native.compare.lt-to-le", 5));
        Assert.Equal(MutantStatus.Killed, await RunAsync("native.compare.eq-to-ne", 17));

        // result *= base as result += base: 21 is not 1024.
        Assert.Equal(MutantStatus.Killed, await RunAsync("native.arith.mul-to-add", 11));

        // i++ as i--: there is no hit limit in machine code, so the time ends it.
        Assert.Equal(MutantStatus.Timeout, await RunAsync("native.arith.add-to-sub", 10, seconds: 1));
        Assert.Equal(before, await File.ReadAllBytesAsync(Fixture(CompiledKind.Native), token));
    }
}

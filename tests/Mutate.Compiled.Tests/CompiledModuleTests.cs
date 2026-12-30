using System.Runtime.InteropServices;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Compiled.Tests;

/// <summary>
/// End to end on tests/fixtures/compiled-calculator, a C program compiled to WebAssembly and to machine code (its README
/// says how). Skipped when the engine is not built.
/// </summary>
public sealed class CompiledModuleTests : IDisposable
{
    private readonly string _output = Directory.CreateTempSubdirectory("mutate-wasm-").FullName;

    public void Dispose() => TestFolder.Delete(_output);

    private static string Program(CompiledKind kind) =>
        kind == CompiledKind.Wasm ? "calculator.wasm" : OperatingSystem.IsWindows() ? "calculator.exe" : "calculator";

    private static string Fixture(CompiledKind kind)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
            {
                return Path.Combine(directory.FullName, "tests", "fixtures", "compiled-calculator", Program(kind));
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }

    private async Task<(CompiledTestRunner Runner, IReadOnlyList<Mutant> Mutants)> BuildAsync(CompiledKind kind)
    {
        Assert.SkipUnless(kind == CompiledKind.Wasm || ((OperatingSystem.IsLinux() || OperatingSystem.IsWindows()) && RuntimeInformation.ProcessArchitecture == Architecture.X64), "The programs are for Linux and Windows on x64.");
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

    /// <summary>Builds a project in the output folder with the LLVM engine.</summary>
    private async Task<(CompiledTestRunner Runner, IReadOnlyList<Mutant> Mutants, IReadOnlyList<string> Errors)> BuildAsync(string command, params string[] programs)
    {
        CompiledEngine engine;
        try
        {
            engine = CompiledEngine.Locate(CompiledKind.Llvm);
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        var module = new CompiledLanguageModule(engine, [command], programs);
        MutationBuildResult result = await module.BuildAsync(new MutationBuildRequest(Path.Combine(_output, "build"), Path.Combine(_output, ".mutate"), MutationFilter.All), TestContext.Current.CancellationToken);
        return (new CompiledTestRunner(new CompiledTestRunnerOptions
        {
            Engine = engine,
            Modules = module.Modules,
            MutatedModules = module.MutatedModules,
            ProjectDirectory = _output,
            Concurrency = 2,
        }), result.Mutants, result.Errors);
    }

    private void Write(string path, string text)
    {
        string file = Path.Combine(_output, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private const string NoLlvm = "The LLVM engine works on Linux and macOS.";

    private static bool OnPath(string program) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Any(folder => File.Exists(Path.Combine(folder, program)));

    [Fact]
    public async Task LLVM_mutants_are_placed_during_a_clang_build()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NoLlvm);
        Assert.SkipUnless(OnPath("clang"), "clang is not installed.");
        string fixture = Path.GetDirectoryName(Fixture(CompiledKind.Native))!;
        foreach (string file in (string[])["src/calculator.c", "src/calculator.h", "tests/main.c"])
        {
            Write(file, await File.ReadAllTextAsync(Path.Combine(fixture, file), TestContext.Current.CancellationToken));
        }

        // The compiler goes by several names, and a program can be linked in the same step or later.
        (CompiledTestRunner runner, IReadOnlyList<Mutant> mutants, IReadOnlyList<string> errors) =
            await BuildAsync("gcc -O2 -c src/calculator.c -o calculator.o && $CC tests/main.c calculator.o -o calculator");
        await using CompiledTestRunner _ = runner;
        CancellationToken token = TestContext.Current.CancellationToken;

        Assert.Empty(errors);
        Assert.All(mutants, m => Assert.Equal("src/calculator.c", m.FilePath));
        Assert.Contains("llvm.arith.mul-to-div", mutants.Where(m => m.Location.StartLine == 4).Select(m => m.MutatorId));
        TestCoverage test = Assert.Single((await runner.RunCoveragePassAsync(token)).Tests);
        Assert.Equal(("0:main", "calculator > main", true), (test.TestId, test.DisplayName, test.Passed));
        Assert.Equal(mutants.Select(m => m.Id), test.CoveredMutantIds.Order());

        async Task<MutantStatus> RunAsync(string mutator, int line) => (await runner.RunMutantAsync(
            mutants.First(m => m.MutatorId == mutator && m.Location.StartLine == line).Id, [test.TestId], TimeSpan.FromSeconds(30), false, 1000, token)).Status;

        Assert.Equal(MutantStatus.Killed, await RunAsync("llvm.compare.lt-to-ge", 5));
        Assert.Equal(MutantStatus.Survived, await RunAsync("llvm.compare.lt-to-le", 5));
        Assert.Equal(MutantStatus.HitLimit, await RunAsync("llvm.arith.add-to-sub", 10));
    }

    [Fact]
    public async Task LLVM_mutants_are_placed_during_a_cargo_build()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NoLlvm);
        Assert.SkipUnless(OnPath("cargo"), "cargo is not installed.");
        Write("Cargo.toml", "[package]\nname = \"shop\"\nversion = \"0.1.0\"\nedition = \"2021\"\n");
        Write("src/lib.rs", "pub fn total(price: i32, count: i32) -> i32 {\n    price * count + 5\n}\n");
        Write("tests/total.rs", "#[test]\nfn adds_shipping() {\n    assert!(std::path::Path::new(\"Cargo.toml\").exists());\n    assert_eq!(shop::total(2, 3), 11);\n}\n\n#[test]\nfn is_positive() {\n    assert!(shop::total(1, 1) > 0);\n}\n");

        (CompiledTestRunner runner, IReadOnlyList<Mutant> mutants, IReadOnlyList<string> errors) = await BuildAsync("cargo test --no-run --offline");
        await using CompiledTestRunner _ = runner;
        Assert.SkipWhen(errors is [var error] && error.Contains("llvm-tools", StringComparison.Ordinal), "The Rust toolchain has no LLVM tools.");

        Assert.Empty(errors);
        Assert.Equal(["llvm.arith.mul-to-div", "llvm.arith.add-to-sub", "llvm.number.increment"], mutants.Select(m => m.MutatorId));
        CancellationToken token = TestContext.Current.CancellationToken;
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);
        string[] tests = [.. coverage.Tests.Where(t => t.CoveredMutantIds.Count > 0).Select(t => t.TestId).Order()];
        Assert.Equal(["adds_shipping", "is_positive"], tests.Select(t => t.Split(':')[1]));
        foreach (Mutant mutant in mutants)
        {
            MutantRunResult run = await runner.RunMutantAsync(mutant.Id, tests, TimeSpan.FromSeconds(30), false, 1000, token);
            Assert.Equal((MutantStatus.Killed, tests[0]), (run.Status, run.KillingTestId));
        }
    }

    [Fact]
    public async Task An_LLVM_build_that_fails_or_links_the_wrong_programs_says_so()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NoLlvm);
        Assert.SkipUnless(OnPath("clang"), "clang is not installed.");
        Write("a.c", "int main(void) { return 0; }\n");

        Assert.StartsWith("mutate-llvm-core failed: The build failed (echo no; exit 3): exit status: 3\nno", Assert.Single((await BuildAsync("echo no; exit 3")).Errors), StringComparison.Ordinal);
        Assert.Contains("The build linked no program.", Assert.Single((await BuildAsync("cc -c a.c")).Errors), StringComparison.Ordinal);
        Assert.EndsWith("Name the ones that run the tests with --llvm-program:\n  a\n  b", Assert.Single((await BuildAsync("cc a.c -o a && cc a.c -o b")).Errors), StringComparison.Ordinal);
        Assert.EndsWith("The build linked no program " + Path.Combine(_output, "c*") + ". It linked:\n  a", Assert.Single((await BuildAsync("cc a.c -o a", "c*")).Errors), StringComparison.Ordinal);
    }
}

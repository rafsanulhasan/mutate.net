using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Compiled.Tests;

/// <summary><see cref="CompiledLanguageModule"/> with a fake engine.</summary>
public sealed class CompiledBuildTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-wasm-build-").FullName;
    private readonly FakeCommand _core = new();

    public void Dispose()
    {
        _core.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static string Answer(int mutants, params string[] warnings) => JsonSerializer.Serialize(new
    {
        mutants = Enumerable.Range(1, mutants).Select(id => new
        {
            id,
            key = $"{id:x32}",
            mutatorId = "wasm.compare.lt-to-le",
            description = "i32.lt_s to i32.le_s",
            filePath = "src/a.c",
            location = new { startLine = 3, startColumn = 7, endLine = 3, endColumn = 8, spanStart = 40, spanLength = 1 },
            originalText = "<",
            replacementText = "<=",
        }),
        modules = new[] { "/out/0.wasm" },
        warnings,
    });

    private Task<MutationBuildResult> BuildAsync(CompiledLanguageModule module, MutationFilter? filter = null) => module.BuildAsync(
        new MutationBuildRequest(Path.Combine(_root, "shop", "a.wasm"), Path.Combine(_root, "out"), filter ?? MutationFilter.All), TestContext.Current.CancellationToken);

    [Fact]
    public async Task The_mutants_are_placed_in_copies_of_the_modules()
    {
        _core.Answer(new FakeAnswer { Output = Answer(1, "b.wasm has no debug information.") });
        var module = new CompiledLanguageModule(new CompiledEngine(CompiledKind.Wasm, _core.FilePath), ["a.wasm", "b.wasm"]);

        MutationBuildResult result = await BuildAsync(module, new MutationFilter { IncludeFiles = ["src/**"], ExcludeFiles = ["src/gen/**"], ExcludeMutators = ["wasm.number.*"] });

        string output = Path.Combine(_root, "out", "wasm");
        Assert.Equal(
            ["instrument", "--root", Path.Combine(_root, "shop"), "--out", output, "--module", "a.wasm", "--module", "b.wasm", "--mutate", "src/**", "--mutate", "!src/gen/**", "--exclude-mutator", "wasm.number.*"],
            Assert.Single(_core.Calls).Arguments);
        Assert.Equal(("shop", "wasm", output), (result.ProjectName, result.Language, result.ArtifactPath));
        Assert.Equal(["b.wasm has no debug information."], result.Warnings);
        Assert.Empty(result.Errors);
        Assert.Equal(["/out/0.wasm"], module.MutatedModules);
        Mutant mutant = Assert.Single(result.Mutants);
        Assert.Equal((1, "wasm.compare.lt-to-le", "src/a.c", "<", "<=", MutantStatus.Pending), (mutant.Id, mutant.MutatorId, mutant.FilePath, mutant.OriginalText, mutant.ReplacementText, mutant.Status));
        Assert.Equal(new SourceLocation(3, 7, 3, 8, 40, 1), mutant.Location);
    }

    [Fact]
    public async Task Without_a_mutant_the_warnings_are_why_the_run_fails()
    {
        _core.Answer(new FakeAnswer { Output = Answer(0, "No debug information.") });
        MutationBuildResult result = await BuildAsync(new CompiledLanguageModule(new CompiledEngine(CompiledKind.Wasm, _core.FilePath), ["a.wasm"]));

        Assert.Equal(["No debug information."], result.Errors);
        Assert.Empty(result.Warnings);
        Assert.Null(result.ArtifactPath);

        _core.Answer(new FakeAnswer { Output = Answer(0) });
        Assert.Empty((await BuildAsync(new CompiledLanguageModule(new CompiledEngine(CompiledKind.Wasm, _core.FilePath), ["a.wasm"]))).Errors);
    }

    [Fact]
    public async Task An_engine_that_fails_fails_the_build()
    {
        _core.Answer(new FakeAnswer { Error = "a.wasm: not a module", ExitCode = 2 });

        Assert.Equal(["mutate-wasm-core failed: a.wasm: not a module"], (await BuildAsync(new CompiledLanguageModule(new CompiledEngine(CompiledKind.Wasm, _core.FilePath), ["a.wasm"]))).Errors);
    }

    [Fact]
    public void The_engine_lists_its_mutators()
    {
        _core.Answer(new FakeAnswer { WhenArgument = "list-mutators", Output = "wasm.arith.add-to-sub\ta + to -\n" });

        Assert.Equal([new MutatorDescriptor("wasm.arith.add-to-sub", "wasm.arith", "a + to -")], new CompiledLanguageModule(new CompiledEngine(CompiledKind.Wasm, _core.FilePath), []).Mutators);
    }

    [Fact]
    public async Task Programs_have_an_engine_of_their_own()
    {
        _core.Answer(new FakeAnswer { Error = "shop: not for this system", ExitCode = 2 });
        MutationBuildResult result = await BuildAsync(new CompiledLanguageModule(new CompiledEngine(CompiledKind.Native, _core.FilePath), ["shop"]));

        Assert.Equal("native", result.Language);
        Assert.Equal(["mutate-native-core failed: shop: not for this system"], result.Errors);
        Assert.Equal(Path.Combine(_root, "out", "native"), Assert.Single(_core.Calls).Arguments[4]);
    }

    [Fact]
    public async Task A_build_does_not_come_back_to_the_callers_context()
    {
        _core.Answer(new FakeAnswer { Output = Answer(1) });

        (await new CallersContext().CheckAsync(() => BuildAsync(new CompiledLanguageModule(new CompiledEngine(CompiledKind.Wasm, _core.FilePath), ["a.wasm"])))).Errors.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_module_says_what_it_has_before_and_after_a_build()
    {
        var engine = new CompiledEngine(CompiledKind.Wasm, _core.FilePath);
        var module = new CompiledLanguageModule(engine, ["a.wasm"]);
        Assert.Multiple(
            () => module.Modules.ShouldBe(["a.wasm"]),
            () => module.MutatedModules.ShouldBeEmpty(),
            () => new CompiledLanguageModule(new CompiledEngine(CompiledKind.Llvm, _core.FilePath), ["cargo build"]).Modules.ShouldBeEmpty());
        (await Should.ThrowAsync<ArgumentNullException>(() => module.BuildAsync(null!, TestContext.Current.CancellationToken))).ParamName.ShouldBe("request");

        _core.Answer(new FakeAnswer { Output = Answer(1) });
        MutationBuildResult built = await BuildAsync(module);
        built.Timings!.Phases.Select(p => p.Key).ShouldContain("instrument");

        _core.Answer(new FakeAnswer { Error = "no", ExitCode = 2 });
        MutationBuildResult failed = await BuildAsync(module);
        Assert.Multiple(
            () => failed.Mutants.ShouldBeEmpty(),
            () => failed.Warnings.ShouldBeEmpty());
    }

    [Fact]
    public async Task An_LLVM_build_needs_no_programs()
    {
        _core.Answer(new FakeAnswer { Output = Answer(1) });
        var module = new CompiledLanguageModule(new CompiledEngine(CompiledKind.Llvm, _core.FilePath), ["make"]);

        (await BuildAsync(module)).Errors.ShouldBeEmpty();

        _core.Calls.ShouldHaveSingleItem().Arguments.TakeLast(2).ShouldBe(["--build", "make"]);
    }

    [Fact]
    public void The_mutators_are_asked_for_once()
    {
        _core.Answer(new FakeAnswer { WhenArgument = "list-mutators", Output = "wasm.arith.add-to-sub\ta + to -\n" });
        var module = new CompiledLanguageModule(new CompiledEngine(CompiledKind.Wasm, _core.FilePath), []);

        Assert.Multiple(
            () => module.Mutators.ShouldBeSameAs(module.Mutators),
            () => _core.Calls.ShouldHaveSingleItem());
    }
}

using System.Runtime.InteropServices;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Tree.Tests;

/// <summary>The Rust program that reads Java, C, C++ and PHP: where it is and what it is asked.</summary>
public sealed class TreeEngineTests : IDisposable
{
    private static readonly string s_name = OperatingSystem.IsWindows() ? "mutate-tree-core.exe" : "mutate-tree-core";
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-tree-engine-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Touch(params string[] path)
    {
        string file = Path.Combine([_root, .. path]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "");
        return file;
    }

    [Fact]
    public void The_variable_names_it()
    {
        string own = Touch("own", s_name);

        Assert.Multiple(
            () => TreeEngine.Locate(v => v == "MUTATE_TREE_CORE" ? Path.Combine(_root, "x", "..", "own", s_name) : null, _root).CorePath.ShouldBe(own),
            () => Should.Throw<InvalidOperationException>(() => TreeEngine.Locate(_ => own + "x", _root)).Message.ShouldBe($"MUTATE_TREE_CORE points to {own}x, which does not exist."));
    }

    [Fact]
    public void Else_it_comes_with_the_tool_or_from_a_build_in_a_folder_above()
    {
        string tool = Path.Combine(_root, "src", "bin");
        Directory.CreateDirectory(tool);
        Should.Throw<InvalidOperationException>(() => TreeEngine.Locate(_ => "", tool)).Message.ShouldBe("The engine for Java, C, C++ and PHP (mutate-tree-core) was not found. Build rust/mutate-tree-core, or set MUTATE_TREE_CORE.");

        string built = Touch("rust", "mutate-tree-core", "target", "release", s_name);
        TreeEngine.Locate(_ => null, tool).CorePath.ShouldBe(built);

        string bundled = Touch("src", "bin", "tree", "native", RuntimeInformation.RuntimeIdentifier, s_name);
        TreeEngine.Locate(_ => null, tool).CorePath.ShouldBe(bundled);
    }

    [Fact]
    public void It_lists_its_mutators()
    {
        using var core = new FakeCommand(new FakeAnswer { Output = "arith.plus-to-minus\ta + b\tto a - b\r\n\n rel.lt-to-le\ta < b \n" });

        Assert.Multiple(
            () => new TreeEngine(core.FilePath).Mutators("php").ShouldBe([new MutatorDescriptor("arith.plus-to-minus", "arith", "a + b\tto a - b"), new MutatorDescriptor("rel.lt-to-le", "rel", "a < b")]),
            () => core.Calls.ShouldHaveSingleItem().Arguments.ShouldBe(["list-mutators", "--language", "php"]));
    }

    private TreeInstrumentation What(MutationFilter? filter = null) => new("c", _root, Path.Combine(_root, "out"), ["a.c", "b.c"], filter ?? MutationFilter.All);

    private const string Answer = """
        {"mutants":[{"id":7,"key":"000000000000000000000000000000ff","mutatorId":"arith.plus-to-minus","description":"+ to -","filePath":"a.c",
        "location":{"startLine":1,"startColumn":2,"endLine":3,"endColumn":4,"spanStart":5,"spanLength":6},"originalText":"a + b","replacementText":"a - b","static":true}],
        "errors":["no"],"warnings":["hm","so"],"placed":{"a.c":[[7,1,2,3,4,5,6]]}}
        """;

    [Fact]
    public async Task It_is_told_what_to_mutate_and_its_answer_is_read()
    {
        using var core = new FakeCommand(new FakeAnswer { Output = Answer, DelayMilliseconds = 50 });
        var caller = new CallersContext();
        var filter = new MutationFilter { IncludeFiles = ["src/**"], ExcludeFiles = ["old/**"], ExcludeMutators = ["rel.*"] };

        TreeOutput output = await caller.CheckAsync(() => new TreeEngine(core.FilePath).InstrumentAsync(What(filter), [3, 4], Token));

        FakeCall call = core.Calls.ShouldHaveSingleItem();
        Assert.Multiple(
            () => call.Arguments.ShouldBe(["instrument", "--language", "c", "--root", _root, "--out", Path.Combine(_root, "out"), "--source", "a.c", "--source", "b.c", "--mutate", "src/**", "--mutate", "!old/**", "--exclude-mutator", "rel.*", "--skip", "3,4"]),
            () => call.Directory.ShouldBe(_root),
            () => output.Errors.ShouldBe(["no"]),
            () => output.Warnings.ShouldBe(["hm", "so"]),
            () => output.Placed["a.c"].ShouldHaveSingleItem().ShouldBe(new PlacedMutant(7, 1..2, 3..4, 5..6)));
        Mutant mutant = output.Mutants.ShouldHaveSingleItem();
        Assert.Multiple(
            () => (mutant.Id, mutant.MutatorId, mutant.Description, mutant.FilePath, mutant.OriginalText, mutant.ReplacementText, mutant.RunsOncePerProcess).ShouldBe((7, "arith.plus-to-minus", "+ to -", "a.c", "a + b", "a - b", true)),
            () => mutant.Location.ShouldBe(new SourceLocation(1, 2, 3, 4, 5, 6)));
    }

    [Fact]
    public async Task Its_failure_says_why()
    {
        using var core = new FakeCommand(new FakeAnswer { Error = " bad syntax \n", ExitCode = 2 });
        var engine = new TreeEngine(core.FilePath);

        (await Should.ThrowAsync<InvalidOperationException>(() => engine.InstrumentAsync(What(), [], Token))).Message.ShouldBe("mutate-tree-core failed: bad syntax");
        (await Should.ThrowAsync<ArgumentNullException>(() => engine.InstrumentAsync(null!, [], Token))).ParamName.ShouldBe("what");
    }

    [Fact]
    public async Task It_lists_the_files_that_can_hold_mutants()
    {
        using var core = new FakeCommand(new FakeAnswer { Output = """["a.c","src/b.c"]""", DelayMilliseconds = 50 });
        var engine = new TreeEngine(core.FilePath);

        IReadOnlyList<string> files = await new CallersContext().CheckAsync(() => engine.FilesAsync("c", _root, ["src"], new MutationFilter { IncludeFiles = ["*.c"], ExcludeFiles = ["x.c"] }, Token));

        FakeCall call = core.Calls.ShouldHaveSingleItem();
        Assert.Multiple(
            () => files.ShouldBe(["a.c", "src/b.c"]),
            () => call.Arguments.ShouldBe(["files", "--language", "c", "--root", _root, "--source", "src", "--mutate", "*.c", "--mutate", "!x.c"]),
            () => call.Directory.ShouldBe(_root));
        (await Should.ThrowAsync<ArgumentNullException>(() => engine.FilesAsync("c", _root, [], null!, Token))).ParamName.ShouldBe("filter");
    }
}

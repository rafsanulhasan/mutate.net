using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Go.Tests;

/// <summary><see cref="GoLanguageModule"/> with a fake engine and a fake go, so every answer they can give is covered.</summary>
public sealed class GoBuildTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-go-build-").FullName;
    private readonly FakeCommand _core = new();
    private readonly FakeCommand _go = new(new FakeAnswer());

    private string Module => Path.Combine(_root, "shop");

    private string Output => Path.Combine(_root, "out");

    private string Sandbox => Path.Combine(Output, "go", "src");

    private string Binaries => Path.Combine(Output, "go", "bin");

    public GoBuildTests()
    {
        Directory.CreateDirectory(Module);
        File.WriteAllText(Path.Combine(Module, "go.mod"), "// the shop\nmodule   \"example.com/shop\"  \n\ngo 1.24\n");
        File.WriteAllText(Path.Combine(Module, "shop.go"), "package shop\n");
    }

    public void Dispose()
    {
        _core.Dispose();
        _go.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static object MutantJson(int id) => new
    {
        id,
        key = new string('a', 31) + id,
        mutatorId = "arith.plus-to-minus",
        description = "a + b → a - b",
        filePath = "shop.go",
        location = new { startLine = 1, startColumn = 2, endLine = 3, endColumn = 4, spanStart = 5, spanLength = 6 },
        originalText = "a + b",
        replacementText = "a - b",
        @static = id == 2,
    };

    private static string Json(int mutants = 2, string?[]? errors = null, object? placed = null, string[]? tested = null, string[]? untested = null) => JsonSerializer.Serialize(new
    {
        errors = errors ?? [],
        mutants = Enumerable.Range(1, mutants).Select(MutantJson),
        placed = placed ?? new Dictionary<string, int[][]>(),
        packages = (tested ?? ["."]).Select(d => new { importPath = "example.com/" + d, dir = d, hasTests = true })
            .Concat((untested ?? []).Select(d => new { importPath = "example.com/" + d, dir = d, hasTests = false })),
    });

    private GoLanguageModule Create() => new(new GoEngine(_core.FilePath, _go.FilePath));

    private Task<MutationBuildResult> BuildAsync(GoLanguageModule module, string? project = null, MutationFilter? filter = null) =>
        module.BuildAsync(new MutationBuildRequest(project ?? Path.Combine(Module, "go.mod"), Output, filter ?? MutationFilter.All), TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("go.mod")]
    [InlineData("")]
    public async Task Builds_the_tested_packages_from_a_copy(string project)
    {
        _core.Answer(new FakeAnswer { Output = Json(tested: [".", "stats/deep"], untested: ["cmd"]) });
        GoLanguageModule module = Create();
        Assert.Empty(module.TestBinaries);

        MutationBuildResult result = await BuildAsync(module, Path.Combine(Module, project), new MutationFilter { ExcludeFiles = ["x.go"] });

        Assert.Empty(result.Errors);
        Assert.Equal(("example.com/shop", Path.Combine(Module, "go.mod"), "go", Sandbox), (result.ProjectName, result.ProjectPath, result.Language, result.ArtifactPath));
        Assert.Equal([1, 2], result.Mutants.Select(m => m.Id));
        Assert.All(result.Mutants, m => Assert.Equal(MutantStatus.Pending, m.Status));
        Assert.Equal(["copy", "analyze", "build"], result.Timings.Phases.Select(p => p.Key));
        Assert.True(File.Exists(Path.Combine(Sandbox, "shop.go")));
        Assert.True(Directory.Exists(Binaries));

        FakeCall analyzed = Assert.Single(_core.Calls);
        Assert.Equal(["instrument", "--root", Module, "--out", Sandbox, "--go", _go.FilePath, "--mutate", "!x.go", "--skip", ""], analyzed.Arguments);

        string suffix = OperatingSystem.IsWindows() ? ".exe" : "";
        string first = Path.Combine(Binaries, "0.test" + suffix);
        string second = Path.Combine(Binaries, "1.test" + suffix);
        Assert.Equal(
            [new GoTestBinary("example.com/.", first, Sandbox), new GoTestBinary("example.com/stats/deep", second, Path.Combine(Sandbox, "stats", "deep"))],
            module.TestBinaries.Select(b => b with { Directory = b.Directory.TrimEnd(Path.DirectorySeparatorChar) }));
        FakeCall[] builds = [.. _go.Calls.OrderBy(c => c.Arguments[5], StringComparer.Ordinal)];
        Assert.Equal(["test", "-c", "-vet=off", "-gcflags=-e", "-o", first, "."], builds[0].Arguments);
        Assert.Equal(["test", "-c", "-vet=off", "-gcflags=-e", "-o", second, "./stats/deep"], builds[1].Arguments);
        Assert.Equal(2, builds.Length);
        Assert.All(builds, b => Assert.EndsWith(Path.Combine("out", "go", "src"), b.Directory, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_module_without_a_name_is_named_after_its_folder()
    {
        File.WriteAllText(Path.Combine(Module, "go.mod"), "go 1.24\n");
        _core.Answer(new FakeAnswer { Output = Json() });

        Assert.Equal("shop", (await BuildAsync(Create())).ProjectName);
    }

    [Fact]
    public async Task A_new_build_starts_from_an_empty_copy()
    {
        Directory.CreateDirectory(Path.Combine(Sandbox, "old"));
        File.WriteAllText(Path.Combine(Sandbox, "old", "old.go"), "package old\n");
        _core.Answer(new FakeAnswer { Output = Json() });

        await BuildAsync(Create());

        Assert.False(Directory.Exists(Path.Combine(Sandbox, "old")));
    }

    [Fact]
    public async Task Mutants_that_do_not_compile_are_left_out_and_the_build_runs_again()
    {
        File.WriteAllText(Path.Combine(Module, "shop.go"), "package shop\nfunc F() {}\n");
        var placed = new Dictionary<string, int[][]> { ["shop.go"] = [[1, 0, 12], [2, 13, 25]] };
        _core.Answer(new FakeAnswer { Output = Json(placed: placed) });
        _go.Answer(
            new FakeAnswer { Times = 1, ExitCode = 1, Error = "# shop\nshop.go:2:3: bad mutant\n" },
            new FakeAnswer { Times = 1, ExitCode = 1, Output = "shop.go:1:1: other mutant\n" },
            new FakeAnswer());

        MutationBuildResult result = await BuildAsync(Create());

        Assert.Empty(result.Errors);
        Assert.All(result.Mutants, m => Assert.Equal(MutantStatus.CompileError, m.Status));
        Assert.Equal(["shop.go:1:1: other mutant", "shop.go:2:3: bad mutant"], result.Mutants.Select(m => m.StatusReason));
        Assert.Equal(["", "2", "2,1"], _core.Calls.Select(c => c.Arguments[^1]));
        Assert.Equal(["copy", "analyze", "build", "analyze 2", "build 2", "analyze 3", "build 3"], result.Timings.Phases.Select(p => p.Key));
    }

    [Fact]
    public async Task A_failing_engine_fails_the_build()
    {
        _core.Answer(new FakeAnswer { ExitCode = 1, Error = "no go files" });

        MutationBuildResult result = await BuildAsync(Create());

        Assert.Equal(["mutate-go-core failed: no go files"], result.Errors);
        Assert.Empty(result.Mutants);
        Assert.Equal(("shop", Path.Combine(Module, "go.mod"), "go"), (result.ProjectName, result.ProjectPath, result.Language));
        Assert.Equal(["copy"], result.Timings.Phases.Select(p => p.Key));
        Assert.Null(result.ArtifactPath);
    }

    [Fact]
    public async Task Errors_the_engine_finds_in_the_code_fail_the_build()
    {
        _core.Answer(new FakeAnswer { Output = Json(errors: ["shop.go:1: undefined: x", null]) });

        Assert.Equal(["shop.go:1: undefined: x", ""], (await BuildAsync(Create())).Errors);
        Assert.Empty(_go.Calls);
    }

    [Fact]
    public async Task An_error_outside_every_mutant_fails_the_build_with_the_first_ten_outputs()
    {
        _core.Answer(new FakeAnswer { Output = Json(tested: [.. Enumerable.Range(0, 11).Select(i => "p" + i)]) });
        _go.Answer(new FakeAnswer { ExitCode = 1, Error = "\n go is broken" });

        MutationBuildResult result = await BuildAsync(Create());

        Assert.Equal(["The mutated module does not compile, and the errors are not in a mutant:", .. Enumerable.Repeat("go is broken", 10)], result.Errors);
        Assert.Single(_core.Calls);
    }

    [Fact]
    public async Task Gives_up_after_twenty_builds()
    {
        _core.Answer(new FakeAnswer { Output = Json(placed: new Dictionary<string, int[][]> { ["shop.go"] = [[1, 0, 12]] }) });
        _go.Answer(new FakeAnswer { ExitCode = 1, Error = "shop.go:1:1: still bad" });

        MutationBuildResult result = await BuildAsync(Create());

        Assert.Equal(["The mutated module does not compile, and the errors are not in a mutant:", "shop.go:1:1: still bad"], result.Errors);
        Assert.Equal(20, _core.Calls.Count);
    }

    [Fact]
    public async Task Builds_as_many_packages_at_once_as_half_the_cores()
    {
        int limit = Platform.HalfTheCores(Environment.ProcessorCount);
        _core.Answer(new FakeAnswer { Output = Json(tested: [.. Enumerable.Range(0, (limit * 2) + 1).Select(i => "p" + i)]) });
        _go.Answer(new FakeAnswer { DelayMilliseconds = 300 });

        await BuildAsync(Create());

        Assert.InRange(AtOnce(_go.Calls), 1, limit);
    }

    private static int AtOnce(IReadOnlyList<FakeCall> calls) => calls.Max(c => calls.Count(o => o.Started <= c.Started && c.Started < o.Ended));

    [Fact]
    public async Task The_mutators_come_from_the_engine_once()
    {
        _core.Answer(new FakeAnswer { WhenArgument = "list-mutators", Output = "arith.plus-to-minus\ta + b → a - b\n\n  \nbool.negate\n" });
        GoLanguageModule module = Create();

        Assert.Equal(
            [new MutatorDescriptor("arith.plus-to-minus", "arith", "a + b → a - b"), new MutatorDescriptor("bool.negate", "bool", "bool.negate")],
            module.Mutators);
        Assert.Same(module.Mutators, module.Mutators);
        await Task.CompletedTask;
        Assert.Single(_core.Calls);
    }

    [Fact]
    public Task A_request_is_required() =>
        Assert.ThrowsAsync<ArgumentNullException>("request", () => Create().BuildAsync(null!, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData("go.mod", true)]
    [InlineData("/x/GO.MOD", true)]
    [InlineData("/x/go.sum", false)]
    public void A_project_is_a_go_mod(string path, bool expected) => Assert.Equal(expected, GoLanguageModule.IsProject(path));

    [Fact]
    public void Reads_the_engine_output()
    {
        (List<Mutant> mutants, List<string> errors, Dictionary<string, List<(int Id, int Start, int End)>> placed, List<(string ImportPath, string Dir)> tested) =
            GoLanguageModule.Parse(Json(placed: new Dictionary<string, int[][]> { ["a.go"] = [[1, 10, 20], [2, 30, 40]] }, tested: ["a"], untested: ["b"]));

        Assert.Empty(errors);
        Mutant mutant = mutants[0];
        Assert.Equal(("arith.plus-to-minus", "a + b → a - b", "shop.go", "a + b", "a - b"), (mutant.MutatorId, mutant.Description, mutant.FilePath, mutant.OriginalText, mutant.ReplacementText));
        Assert.Equal(new SourceLocation(1, 2, 3, 4, 5, 6), mutant.Location);
        Assert.Equal(MutantKey.Parse(new string('a', 31) + "1"), mutant.Key);
        Assert.Equal([false, true], mutants.Select(m => m.RunsOncePerProcess));
        Assert.Equal([(1, 10, 20), (2, 30, 40)], placed["a.go"]);
        Assert.Equal([("example.com/a", "a")], tested);
    }

    [Theory]
    [InlineData("""{"errors":[],"mutants":[],"placed":{}}""")]
    [InlineData("""{"errors":[],"mutants":[],"placed":{},"packages":null}""")]
    public void A_module_can_have_no_packages(string json) => Assert.Empty(GoLanguageModule.Parse(json).Tested);

    [Fact]
    public void Copies_everything_but_version_control_and_earlier_output()
    {
        foreach (string file in new[] { "a.go", ".git/HEAD", ".mutate/x", "reports/r", "sub/b.go", "sub/.git/c", "zz/d.go" })
        {
            string path = Path.Combine(Module, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "new");
        }

        string to = Path.Combine(_root, "copy");
        Directory.CreateDirectory(to);
        File.WriteAllText(Path.Combine(to, "a.go"), "old");

        GoLanguageModule.Copy(Module, to, Path.Combine(Module, "reports"));

        Assert.Equal(
            ["a.go", "go.mod", "shop.go", "sub/b.go", "zz/d.go"],
            Directory.GetFiles(to, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(to, f).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Equal("new", File.ReadAllText(Path.Combine(to, "a.go")));
    }

    [Theory]
    [InlineData("replace example.com/a => ../a", "../a")]
    [InlineData("\texample.com/a v1.0.0 => ./a // here", "./a")]
    [InlineData("replace example.com/a => example.com/b v1.0.0", "")]
    public void Finds_the_folder_of_a_replaced_module(string line, string folder) =>
        Assert.Equal(folder, GoLanguageModule.ReplacementFolder().Match(line).Groups["path"].Value);

    [Fact]
    public async Task A_build_does_not_come_back_to_the_callers_context()
    {
        _core.Answer(new FakeAnswer { Output = Json() });

        Assert.Empty((await new CallersContext().CheckAsync(() => BuildAsync(Create()))).Errors);
    }

    [Fact]
    public async Task A_module_next_to_the_project_is_found_from_the_copy()
    {
        File.WriteAllText(Path.Combine(Module, "go.mod"), "module shop\n\nreplace example.com/near => ./near\n\nreplace example.com/far => ../far\n");
        _core.Answer(new FakeAnswer { Output = Json() });

        await BuildAsync(Create());

        string far = Path.Combine(_root, "far").Replace('\\', '/');
        Assert.Equal($"module shop\n\nreplace example.com/near => ./near\n\nreplace example.com/far => {far}\n", File.ReadAllText(Path.Combine(Sandbox, "go.mod")));
    }
}

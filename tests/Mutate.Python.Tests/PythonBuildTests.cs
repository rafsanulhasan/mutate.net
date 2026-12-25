using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Python.Tests;

/// <summary><see cref="PythonLanguageModule"/> with a fake engine and a fake Python, so every answer they can give is covered.</summary>
public sealed class PythonBuildTests : IDisposable
{
    private const string NoErrors = "[]";
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-python-build-").FullName;
    private readonly FakeCommand _core = new();
    private readonly FakeCommand _python = new();

    private string Project => Path.Combine(_root, "shop");

    private string Manifest => Path.Combine(Project, "pyproject.toml");

    private string Output => Path.Combine(_root, "out");

    private string Sandbox => Path.Combine(Output, "python", "src");

    private string Runtime => Path.Combine(Output, "python", "runtime");

    public PythonBuildTests()
    {
        Directory.CreateDirectory(Project);
        File.WriteAllText(Manifest, "[project]\nname = \"the-shop\"\n");
        File.WriteAllText(Path.Combine(Project, "shop.py"), "a = 1\nb = 2\n");
        Python(new FakeAnswer { Output = NoErrors });
    }

    public void Dispose()
    {
        _core.Dispose();
        _python.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private void Python(params FakeAnswer[] compiles) => _python.Answer([new FakeAnswer { WhenArgument = "import pytest" }, .. compiles]);

    private static object MutantJson(int id) => new
    {
        id,
        key = new string('a', 31) + id,
        mutatorId = "arith.plus-to-minus",
        description = "a + b → a - b",
        filePath = "shop.py",
        location = new { startLine = 1, startColumn = 2, endLine = 3, endColumn = 4, spanStart = 5, spanLength = 6 },
        originalText = "a + b",
        replacementText = "a - b",
        @static = id == 2,
    };

    private static string Json(string?[]? errors = null, object? placed = null) => JsonSerializer.Serialize(new
    {
        errors = errors ?? [],
        mutants = Enumerable.Range(1, 2).Select(MutantJson),
        placed = placed ?? new Dictionary<string, int[][]> { ["shop.py"] = [[1, 0, 5], [2, 6, 11]] },
    });

    private static string Errors(params (string? File, int Line, int Column, string? Message)[] errors) =>
        JsonSerializer.Serialize(errors.Select(e => new { file = e.File, line = e.Line, column = e.Column, message = e.Message }));

    private PythonLanguageModule Create() => new(new PythonEngine(_core.FilePath, _python.FilePath));

    private Task<MutationBuildResult> BuildAsync(PythonLanguageModule module, string? project = null, MutationFilter? filter = null) =>
        module.BuildAsync(new MutationBuildRequest(project ?? Manifest, Output, filter ?? MutationFilter.All), TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("pyproject.toml")]
    [InlineData("")]
    public async Task Compiles_the_mutants_in_a_copy(string project)
    {
        _core.Answer(new FakeAnswer { Output = Json() });
        PythonLanguageModule module = Create();
        Assert.Null(module.SandboxDirectory);

        MutationBuildResult result = await BuildAsync(module, Path.Combine(Project, project), new MutationFilter { ExcludeFiles = ["x.py"] });

        Assert.Empty(result.Errors);
        Assert.Equal(("the-shop", Manifest, "python", Sandbox), (result.ProjectName, result.ProjectPath, result.Language, result.ArtifactPath));
        Assert.Equal([1, 2], result.Mutants.Select(m => m.Id));
        Assert.All(result.Mutants, m => Assert.Equal(MutantStatus.Pending, m.Status));
        Assert.Equal(["copy", "analyze", "compile"], result.Timings.Phases.Select(p => p.Key));
        Assert.Equal((Sandbox, Runtime, Project), (module.SandboxDirectory, module.RuntimeDirectory, module.ProjectRoot));
        Assert.Equal("""{"files":{"shop.py":[[1,1,3],[2,1,3]]}}""", File.ReadAllText(module.MutantMapFile!));
        Assert.Equal(Path.Combine(Runtime, "mutants.json"), module.MutantMapFile);
        Assert.True(File.Exists(Path.Combine(Sandbox, "shop.py")));
        foreach (string name in new[] { "__mutate_runtime__.py", "__mutate_plugin__.py", "__mutate_compile__.py" })
        {
            Assert.Equal(PythonLanguageModule.Resource(name), File.ReadAllText(Path.Combine(Runtime, name)));
        }

        FakeCall analyzed = Assert.Single(_core.Calls);
        Assert.Equal(["instrument", "--root", Project, "--out", Sandbox, "--mutate", "!x.py", "--skip", ""], analyzed.Arguments);
        Assert.EndsWith("shop", analyzed.Directory, StringComparison.Ordinal);
        Assert.Equal(["-c", "import pytest"], _python.Calls[0].Arguments);
        Assert.Equal([Path.Combine(Runtime, "__mutate_compile__.py"), "shop.py"], _python.Calls[1].Arguments);
        Assert.Equal(2, _python.Calls.Count);
        Assert.All(_python.Calls, c => Assert.EndsWith(Path.Combine("python", "src"), c.Directory, StringComparison.Ordinal));
        Assert.StartsWith(Runtime + Path.PathSeparator + Sandbox, _python.Calls[1].Variables["PYTHONPATH"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_mutated_files_there_is_nothing_to_compile()
    {
        _core.Answer(new FakeAnswer { Output = Json(placed: new { }) });

        Assert.Empty((await BuildAsync(Create())).Errors);
        Assert.Single(_python.Calls);
    }

    [Fact]
    public async Task A_new_build_starts_from_an_empty_copy()
    {
        Directory.CreateDirectory(Path.Combine(Sandbox, "old"));
        File.WriteAllText(Path.Combine(Sandbox, "old", "old.py"), "");
        _core.Answer(new FakeAnswer { Output = Json() });

        await BuildAsync(Create());

        Assert.False(Directory.Exists(Path.Combine(Sandbox, "old")));
    }

    [Fact]
    public async Task Missing_pytest_fails_the_build()
    {
        _python.Answer(new FakeAnswer { ExitCode = 1, Error = "ModuleNotFoundError" });

        MutationBuildResult result = await BuildAsync(Create());

        Assert.Equal([$"pytest is not installed for {_python.FilePath}. Install it with: \"{_python.FilePath}\" -m pip install pytest"], result.Errors);
        Assert.Empty(result.Mutants);
        Assert.Equal(("shop", Manifest, "python"), (result.ProjectName, result.ProjectPath, result.Language));
        Assert.Equal(["copy"], result.Timings.Phases.Select(p => p.Key));
        Assert.Null(result.ArtifactPath);
        Assert.Empty(_core.Calls);
    }

    [Fact]
    public async Task A_failing_engine_fails_the_build()
    {
        _core.Answer(new FakeAnswer { ExitCode = 1, Error = "cannot parse" });

        Assert.Equal(["mutate-py-core failed: cannot parse"], (await BuildAsync(Create())).Errors);
    }

    [Fact]
    public async Task Errors_the_engine_finds_in_the_code_fail_the_build()
    {
        _core.Answer(new FakeAnswer { Output = Json(errors: ["shop.py:1: invalid syntax", null]) });

        Assert.Equal(["shop.py:1: invalid syntax", ""], (await BuildAsync(Create())).Errors);
        Assert.Single(_python.Calls);
    }

    [Fact]
    public async Task Mutants_that_do_not_compile_are_left_out_and_the_files_are_written_again()
    {
        _core.Answer(new FakeAnswer { Output = Json() });
        Python(
            new FakeAnswer { Times = 1, Output = Errors(("shop.py", 2, 1, "second is bad")) },
            new FakeAnswer { Times = 1, Output = Errors(("shop.py", 1, 1, "first is bad"), ("shop.py", 2, 1, "again")) },
            new FakeAnswer { Output = NoErrors });
        PythonLanguageModule module = Create();

        MutationBuildResult result = await BuildAsync(module);

        Assert.Empty(result.Errors);
        Assert.All(result.Mutants, m => Assert.Equal(MutantStatus.CompileError, m.Status));
        Assert.Equal(["shop.py:1:1: first is bad", "shop.py:2:1: second is bad"], result.Mutants.Select(m => m.StatusReason));
        Assert.Equal(["", "2", "2,1"], _core.Calls.Select(c => c.Arguments[^1]));
        Assert.Equal(["copy", "analyze", "compile", "analyze 2", "compile 2", "analyze 3", "compile 3"], result.Timings.Phases.Select(p => p.Key));
        Assert.Equal("""{"files":{}}""", File.ReadAllText(module.MutantMapFile!));
    }

    [Fact]
    public async Task Errors_outside_every_mutant_fail_the_build_with_the_first_ten()
    {
        _core.Answer(new FakeAnswer { Output = Json() });
        Python(new FakeAnswer { Output = Errors([.. Enumerable.Range(1, 11).Select(i => ((string?)"other.py", i, 2, (string?)"bad"))]) });

        MutationBuildResult result = await BuildAsync(Create());

        Assert.Equal(["The mutated project does not compile, and the errors are not in a mutant:", .. Enumerable.Range(1, 10).Select(i => $"other.py:{i}:2: bad")], result.Errors);
        Assert.Single(_core.Calls);
    }

    [Fact]
    public async Task An_error_can_have_no_file_and_no_message()
    {
        _core.Answer(new FakeAnswer { Output = Json() });
        Python(new FakeAnswer { Output = Errors((null, 0, 0, "somewhere"), ("x.py", 1, 2, null), (null, 0, 0, null)) });

        Assert.Equal(["The mutated project does not compile, and the errors are not in a mutant:", "somewhere", "x.py:1:2: ", ""], (await BuildAsync(Create())).Errors);
    }

    [Fact]
    public async Task A_failing_compiler_fails_the_build_with_its_output()
    {
        _core.Answer(new FakeAnswer { Output = Json() });
        Python(new FakeAnswer { ExitCode = 3, Error = "\nTraceback ", Output = "and more\n" });

        Assert.Equal(["The mutated project does not compile, and the errors are not in a mutant:", "Traceback and more"], (await BuildAsync(Create())).Errors);
    }

    [Fact]
    public async Task Gives_up_after_ten_builds()
    {
        _core.Answer(new FakeAnswer { Output = Json() });
        Python(new FakeAnswer { Output = Errors(("shop.py", 1, 1, "still bad")) });

        MutationBuildResult result = await BuildAsync(Create());

        Assert.Equal(["The mutated project does not compile, and the errors are not in a mutant:", "shop.py:1:1: still bad"], result.Errors);
        Assert.Equal(10, _core.Calls.Count);
    }

    [Theory]
    [InlineData("[tool.x]\nname = \"tool\"\n[project]\nversion = \"1\"\nnamespace = \"no\"\n  name   =  'my = shop'  \n", "my = shop")]
    [InlineData("[project]\nversion = \"1\"\n[tool.x]\nname = \"tool\"\n", "shop")]
    [InlineData("name = \"top\"\n", "shop")]
    [InlineData("[project]\nname\n", "shop")]
    public async Task The_name_is_the_one_in_the_project_table_or_else_the_folder(string manifest, string expected)
    {
        File.WriteAllText(Manifest, manifest);
        _core.Answer(new FakeAnswer { Output = Json() });

        Assert.Equal(expected, (await BuildAsync(Create())).ProjectName);
    }

    [Fact]
    public async Task A_project_can_have_only_a_setup_file_or_none()
    {
        File.Delete(Manifest);
        string setup = Path.Combine(Project, "setup.py");
        File.WriteAllText(setup, "[project]\nname = 'not toml'\n");
        _core.Answer(new FakeAnswer { Output = Json() });

        MutationBuildResult result = await BuildAsync(Create(), setup);
        Assert.Equal(("shop", setup), (result.ProjectName, result.ProjectPath));

        result = await BuildAsync(Create(), Project);
        Assert.Equal(("shop", Manifest), (result.ProjectName, result.ProjectPath));
    }

    [Fact]
    public void The_mutators_come_from_the_engine_once()
    {
        _core.Answer(new FakeAnswer { WhenArgument = "list-mutators", Output = "arith.plus-to-minus\ta + b → a - b\n\n  \nbool.negate\n" });
        PythonLanguageModule module = Create();

        Assert.Equal(
            [new MutatorDescriptor("arith.plus-to-minus", "arith", "a + b → a - b"), new MutatorDescriptor("bool.negate", "bool", "bool.negate")],
            module.Mutators);
        Assert.Same(module.Mutators, module.Mutators);
        Assert.Single(_core.Calls);
    }

    [Fact]
    public Task A_request_is_required() =>
        Assert.ThrowsAsync<ArgumentNullException>("request", () => Create().BuildAsync(null!, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData("pyproject.toml", true)]
    [InlineData("/x/PyProject.toml", true)]
    [InlineData("/x/Setup.py", true)]
    [InlineData("/x/setup.cfg", false)]
    public void A_project_is_a_pyproject_or_a_setup_file(string path, bool expected) => Assert.Equal(expected, PythonLanguageModule.IsProject(path));

    [Fact]
    public void Reads_the_engine_output()
    {
        (List<Mutant> mutants, List<string> errors, Dictionary<string, List<(int Id, int Start, int End)>> placed) = PythonLanguageModule.Parse(Json());

        Assert.Empty(errors);
        Mutant mutant = mutants[0];
        Assert.Equal(("arith.plus-to-minus", "a + b → a - b", "shop.py", "a + b", "a - b"), (mutant.MutatorId, mutant.Description, mutant.FilePath, mutant.OriginalText, mutant.ReplacementText));
        Assert.Equal(new SourceLocation(1, 2, 3, 4, 5, 6), mutant.Location);
        Assert.Equal(MutantKey.Parse(new string('a', 31) + "1"), mutant.Key);
        Assert.Equal([false, true], mutants.Select(m => m.RunsOncePerProcess));
        Assert.Equal([(1, 0, 5), (2, 6, 11)], placed["shop.py"]);
    }

    [Fact]
    public void A_mutant_the_engine_does_not_call_static_is_not()
    {
        string json = Json().Replace(",\"static\":false", "", StringComparison.Ordinal);
        Assert.NotEqual(Json(), json);

        Assert.False(PythonLanguageModule.Parse(json).Mutants[0].RunsOncePerProcess);
    }

    [Fact]
    public async Task The_mutant_map_has_the_lines_of_the_mutants_that_can_run()
    {
        static Mutant Create(int id, string file, int first, int last, MutantStatus status = MutantStatus.Pending) => new()
        {
            Id = id,
            Key = MutantKey.Parse(new string('a', 32)),
            MutatorId = "m",
            Description = "d",
            FilePath = file,
            Location = new SourceLocation(first, 1, last, 1, 0, 0),
            OriginalText = "",
            ReplacementText = "",
            Status = status,
        };
        string path = Path.Combine(_root, "map.json");

        await PythonLanguageModule.WriteMutantMapAsync(
            path,
            [Create(1, "pkg\\a.py", 2, 4), Create(2, "b.py", 5, 0), Create(3, "pkg\\a.py", 7, 7), Create(4, "b.py", 1, 1, MutantStatus.CompileError)],
            TestContext.Current.CancellationToken);

        Assert.Equal("""{"files":{"pkg/a.py":[[1,2,4],[3,7,7]],"b.py":[[2,5,5]]}}""", File.ReadAllText(path));
    }

    [Fact]
    public void Copies_everything_but_version_control_environments_caches_and_earlier_output()
    {
        string[] skipped =
        [
            ".git", ".mutate", ".venv", "venv", "__pycache__", ".pytest_cache", ".tox", ".nox", "node_modules", ".mypy_cache", ".ruff_cache", "reports", "Venv", "sub/.git",
        ];
        foreach (string file in skipped.Select(f => f + "/x").Concat(["a.py", "sub/b.py", "zz/d.py", "env/pyvenv.cfg", "env/lib/e.py"]))
        {
            string path = Path.Combine(_root, "from", file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "new");
        }

        string to = Path.Combine(_root, "copy");
        Directory.CreateDirectory(to);
        File.WriteAllText(Path.Combine(to, "a.py"), "old");

        PythonLanguageModule.Copy(Path.Combine(_root, "from"), to, Path.Combine(_root, "from", "reports"));

        Assert.Equal(
            ["a.py", "sub/b.py", "zz/d.py"],
            Directory.GetFiles(to, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(to, f).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Equal("new", File.ReadAllText(Path.Combine(to, "a.py")));
    }

    [Fact]
    public void A_missing_resource_is_an_error() =>
        Assert.Equal("The resource nope.py is missing.", Assert.Throws<InvalidOperationException>(() => PythonLanguageModule.Resource("nope.py")).Message);

    [Fact]
    public async Task A_build_does_not_come_back_to_the_callers_context()
    {
        Python(new FakeAnswer { Output = Errors() });
        _core.Answer(new FakeAnswer { Output = Json() });

        (await new CallersContext().CheckAsync(() => BuildAsync(Create()))).Errors.ShouldBeEmpty();
    }
}

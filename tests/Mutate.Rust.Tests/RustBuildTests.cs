using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Rust.Tests;

/// <summary><see cref="RustLanguageModule"/> with a fake engine and a fake cargo, so every answer they can give is covered.</summary>
public sealed class RustBuildTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-rust-build-").FullName;
    private readonly FakeCommand _core = new();
    private readonly FakeCommand _cargo = new();

    private string Workspace => Path.Combine(_root, "ws");

    private string Crate => Path.Combine(Workspace, "crates", "shop");

    private string Manifest => Path.Combine(Crate, "Cargo.toml");

    private string Output => Path.Combine(_root, "out");

    private string Sandbox => Path.Combine(Output, "rust", "src");

    private string Package => Path.Combine(Sandbox, "crates", "shop");

    public RustBuildTests()
    {
        Directory.CreateDirectory(Path.Combine(Crate, "src"));
        File.WriteAllText(Path.Combine(Workspace, "Cargo.toml"), "[workspace]\n");
        File.WriteAllText(Manifest, "[package]\n");
        File.WriteAllText(Path.Combine(Crate, "src", "lib.rs"), "fn f() {}\n");
        Cargo(new FakeAnswer { Output = Artifact });
    }

    public void Dispose()
    {
        _core.Dispose();
        _cargo.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private FakeAnswer Metadata => new()
    {
        WhenArgument = "metadata",
        Output = JsonSerializer.Serialize(new
        {
            workspace_root = Workspace,
            packages = new[]
            {
                new
                {
                    name = "the-shop",
                    manifest_path = Manifest,
                    targets = new[]
                    {
                        new { kind = new[] { "lib" }, src_path = Path.Combine(Crate, "src", "lib.rs") },
                        new { kind = new[] { "bin" }, src_path = Path.Combine(Crate, "src", "bin", "till.rs") },
                    },
                },
            },
        }),
    };

    private string Artifact => JsonSerializer.Serialize(new
    {
        reason = "compiler-artifact",
        manifest_path = Path.Combine(Package, "Cargo.toml"),
        target = new { name = "shop", kind = new[] { "lib" } },
        profile = new { test = true },
        executable = "/t/shop",
    });

    private void Cargo(params FakeAnswer[] builds) => _cargo.Answer([Metadata, .. builds]);

    private static string Error(string message, int start, int end) => JsonSerializer.Serialize(new
    {
        reason = "compiler-message",
        message = new
        {
            level = "error",
            message,
            spans = new[] { new { is_primary = true, file_name = Path.Combine("crates", "shop", "src", "lib.rs"), byte_start = start, byte_end = end } },
        },
    });

    private static object MutantJson(int id) => new
    {
        id,
        key = new string('a', 31) + id,
        mutatorId = "arith.plus-to-minus",
        description = "a + b → a - b",
        filePath = "src/lib.rs",
        location = new { startLine = 1, startColumn = 2, endLine = 3, endColumn = 4, spanStart = 5, spanLength = 6 },
        originalText = "a + b",
        replacementText = "a - b",
    };

    private static string Json(string?[]? errors = null, object? placed = null) => JsonSerializer.Serialize(new
    {
        errors = errors ?? [],
        mutants = Enumerable.Range(1, 2).Select(MutantJson),
        placed = placed ?? new Dictionary<string, int[][]>(),
    });

    private RustLanguageModule Create(string? rustFlags = null) => new(new RustEngine(_core.FilePath, _cargo.FilePath))
    {
        Variable = name => name == "RUSTFLAGS" ? rustFlags : null,
    };

    private Task<MutationBuildResult> BuildAsync(RustLanguageModule module, string? project = null, MutationFilter? filter = null) =>
        module.BuildAsync(new MutationBuildRequest(project ?? Manifest, Output, filter ?? MutationFilter.All), TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("Cargo.toml")]
    [InlineData("")]
    public async Task Builds_the_tests_in_a_copy_of_the_workspace(string project)
    {
        _core.Answer(new FakeAnswer { Output = Json() });
        RustLanguageModule module = Create("-C debuginfo=0");
        Assert.Empty(module.TestBinaries);
        Assert.Null(module.PackageDirectory);

        MutationBuildResult result = await BuildAsync(module, Path.Combine(Crate, project), new MutationFilter { ExcludeFiles = ["x.rs"] });

        Assert.Empty(result.Errors);
        Assert.Equal(("the-shop", Manifest, "rust", Package), (result.ProjectName, result.ProjectPath, result.Language, result.ArtifactPath));
        Assert.Equal([1, 2], result.Mutants.Select(m => m.Id));
        Assert.All(result.Mutants, m => Assert.Equal(MutantStatus.Pending, m.Status));
        Assert.Equal(["metadata", "copy", "analyze", "build"], result.Timings.Phases.Select(p => p.Key));
        Assert.Equal([new TestBinary("shop", "lib", "/t/shop")], module.TestBinaries);
        Assert.Equal(Package, module.PackageDirectory);
        Assert.True(File.Exists(Path.Combine(Sandbox, "Cargo.toml")));
        Assert.True(File.Exists(Path.Combine(Package, "src", "lib.rs")));

        Assert.Equal(
            ["instrument", "--root", Crate, "--out", Package, "--crate-root", "src/lib.rs", "--crate-root", "src/bin/till.rs", "--mutate", "!x.rs", "--skip", ""],
            Assert.Single(_core.Calls).Arguments);
        Assert.Equal(2, _cargo.Calls.Count);
        Assert.Equal(["metadata", "--no-deps", "--format-version", "1", "--manifest-path", Manifest], _cargo.Calls[0].Arguments);
        Assert.EndsWith(Path.Combine("ws", "crates", "shop"), _cargo.Calls[0].Directory, StringComparison.Ordinal);
        Assert.Equal(["test", "--no-run", "--message-format=json", "--manifest-path", Path.Combine(Package, "Cargo.toml")], _cargo.Calls[1].Arguments);
        Assert.EndsWith(Path.Combine("rust", "src", "crates", "shop"), _cargo.Calls[1].Directory, StringComparison.Ordinal);
        Assert.All(_cargo.Calls, c => Assert.Equal(
            (Path.Combine(Output, "rust", "target"), "-C debuginfo=0 --cap-lints=allow", "never"),
            (c.Variables["CARGO_TARGET_DIR"], c.Variables["RUSTFLAGS"], c.Variables["CARGO_TERM_COLOR"])));
    }

    [Fact]
    public void Cargo_does_not_inherit_an_outer_runs_mutant()
    {
        Dictionary<string, string?> environment = RustLanguageModule.CargoEnvironment("t", null);

        Assert.Equal(["CARGO_TARGET_DIR", "CARGO_TERM_COLOR", "MUTATE_ACTIVE", "MUTATE_COVERAGE", "RUSTFLAGS"], environment.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("--cap-lints=allow", environment["RUSTFLAGS"]);
        Assert.Null(environment["MUTATE_ACTIVE"]);
        Assert.Null(environment["MUTATE_COVERAGE"]);
    }

    [Fact]
    public async Task A_new_build_starts_from_an_empty_copy()
    {
        Directory.CreateDirectory(Path.Combine(Sandbox, "old"));
        File.WriteAllText(Path.Combine(Sandbox, "old", "old.rs"), "");
        _core.Answer(new FakeAnswer { Output = Json() });

        await BuildAsync(Create());

        Assert.False(Directory.Exists(Path.Combine(Sandbox, "old")));
    }

    [Fact]
    public async Task Failing_cargo_metadata_fails_the_build()
    {
        _cargo.Answer(new FakeAnswer { ExitCode = 101, Error = "\nerror: bad manifest\n" });

        MutationBuildResult result = await BuildAsync(Create());

        Assert.Equal(["cargo metadata failed: error: bad manifest"], result.Errors);
        Assert.Empty(result.Mutants);
        Assert.Equal(("shop", Manifest, "rust"), (result.ProjectName, result.ProjectPath, result.Language));
        Assert.Equal(["metadata"], result.Timings.Phases.Select(p => p.Key));
        Assert.Null(result.ArtifactPath);
        Assert.Empty(_core.Calls);
    }

    [Fact]
    public async Task A_workspace_manifest_fails_the_build()
    {
        string manifest = Path.Combine(Workspace, "Cargo.toml");

        MutationBuildResult result = await BuildAsync(Create(), manifest);

        Assert.Equal([$"{manifest} has no [package]. Point --project at a package's Cargo.toml, not a virtual workspace."], result.Errors);
        Assert.Empty(_core.Calls);
    }

    [Fact]
    public async Task A_failing_engine_fails_the_build()
    {
        _core.Answer(new FakeAnswer { ExitCode = 1, Error = "cannot parse" });

        Assert.Equal(["mutate-rust-core failed: cannot parse"], (await BuildAsync(Create())).Errors);
        Assert.Single(_cargo.Calls);
    }

    [Fact]
    public async Task Errors_the_engine_finds_in_the_code_fail_the_build()
    {
        _core.Answer(new FakeAnswer { Output = Json(errors: ["src/lib.rs:1: expected `;`", null]) });

        Assert.Equal(["src/lib.rs:1: expected `;`", ""], (await BuildAsync(Create())).Errors);
        Assert.Single(_cargo.Calls);
    }

    [Fact]
    public async Task Mutants_that_do_not_compile_are_left_out_and_the_build_runs_again()
    {
        _core.Answer(new FakeAnswer { Output = Json(placed: new Dictionary<string, int[][]> { ["src/lib.rs"] = [[1, 0, 10], [2, 20, 30]] }) });
        Cargo(
            new FakeAnswer { Times = 1, ExitCode = 101, Output = Error("second is bad", 21, 22) },
            new FakeAnswer { Times = 1, ExitCode = 101, Output = Error("first is bad", 1, 2) + "\n" + Error("second again", 21, 22) },
            new FakeAnswer { Output = Artifact });

        MutationBuildResult result = await BuildAsync(Create());

        Assert.Empty(result.Errors);
        Assert.All(result.Mutants, m => Assert.Equal(MutantStatus.CompileError, m.Status));
        Assert.Equal(["first is bad", "second again"], result.Mutants.Select(m => m.StatusReason));
        Assert.Equal(["", "2", "2,1"], _core.Calls.Select(c => c.Arguments[^1]));
        Assert.Equal(["metadata", "copy", "analyze", "build", "analyze 2", "build 2", "analyze 3", "build 3"], result.Timings.Phases.Select(p => p.Key));
    }

    [Fact]
    public async Task Errors_outside_every_mutant_fail_the_build_with_the_first_ten()
    {
        _core.Answer(new FakeAnswer { Output = Json() });
        Cargo(new FakeAnswer { ExitCode = 101, Output = string.Join('\n', Enumerable.Range(1, 11).Select(i => Error("e" + i, 0, 1))) });

        MutationBuildResult result = await BuildAsync(Create());

        Assert.Equal(["The mutated the-shop does not compile, and the errors are not in a mutant:", .. Enumerable.Range(1, 10).Select(i => "e" + i)], result.Errors);
        Assert.Single(_core.Calls);
    }

    [Fact]
    public async Task Without_compiler_errors_cargos_own_output_says_what_is_wrong()
    {
        _core.Answer(new FakeAnswer { Output = Json() });
        Cargo(new FakeAnswer { ExitCode = 101, Error = "\nerror: no linker\n" });

        Assert.Equal(["The mutated the-shop does not compile, and the errors are not in a mutant:", "error: no linker"], (await BuildAsync(Create())).Errors);
    }

    [Fact]
    public async Task Gives_up_after_ten_builds()
    {
        _core.Answer(new FakeAnswer { Output = Json(placed: new Dictionary<string, int[][]> { ["src/lib.rs"] = [[1, 0, 10]] }) });
        Cargo(new FakeAnswer { ExitCode = 101, Output = Error("still bad", 1, 2) });

        MutationBuildResult result = await BuildAsync(Create());

        Assert.Equal(["The mutated the-shop does not compile, and the errors are not in a mutant:", "still bad"], result.Errors);
        Assert.Equal(10, _core.Calls.Count);
    }

    [Fact]
    public void The_mutators_come_from_the_engine_once()
    {
        _core.Answer(new FakeAnswer { WhenArgument = "list-mutators", Output = "arith.plus-to-minus\ta + b → a - b\n\n  \nbool.negate\n" });
        RustLanguageModule module = Create();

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
    [InlineData("Cargo.toml", true)]
    [InlineData("/x/cargo.TOML", true)]
    [InlineData("/x/Cargo.lock", false)]
    public void A_project_is_a_cargo_toml(string path, bool expected) => Assert.Equal(expected, RustLanguageModule.IsProject(path));

    [Fact]
    public void Reads_the_engine_output()
    {
        (List<Mutant> mutants, List<string> errors, Dictionary<string, List<(int Id, int Start, int End)>> placed) =
            RustLanguageModule.Parse(Json(placed: new Dictionary<string, int[][]> { ["a.rs"] = [[1, 10, 20], [2, 30, 40]] }));

        Assert.Empty(errors);
        Mutant mutant = mutants[0];
        Assert.Equal(("arith.plus-to-minus", "a + b → a - b", "src/lib.rs", "a + b", "a - b"), (mutant.MutatorId, mutant.Description, mutant.FilePath, mutant.OriginalText, mutant.ReplacementText));
        Assert.Equal(new SourceLocation(1, 2, 3, 4, 5, 6), mutant.Location);
        Assert.Equal(MutantKey.Parse(new string('a', 31) + "1"), mutant.Key);
        Assert.Equal([(1, 10, 20), (2, 30, 40)], placed["a.rs"]);
    }

    [Fact]
    public void Copies_everything_but_build_output_version_control_and_earlier_output()
    {
        foreach (string file in new[] { "a.rs", ".git/HEAD", ".mutate/x", "target/debug/y", "reports/r", "sub/b.rs", "sub/target/c", "zz/d.rs" })
        {
            string path = Path.Combine(_root, "from", file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "new");
        }

        string to = Path.Combine(_root, "copy");
        Directory.CreateDirectory(to);
        File.WriteAllText(Path.Combine(to, "a.rs"), "old");

        RustLanguageModule.Copy(Path.Combine(_root, "from"), to, Path.Combine(_root, "from", "reports"));

        Assert.Equal(
            ["a.rs", "sub/b.rs", "zz/d.rs"],
            Directory.GetFiles(to, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(to, f).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Equal("new", File.ReadAllText(Path.Combine(to, "a.rs")));
    }

    [Theory]
    [InlineData("shared = { version = \"1\", path = \"../shared\" }", "../shared")]
    [InlineData("path = '../a b'", "../a b")]
    [InlineData("shared = { path = \"shared\" }", "")]
    [InlineData("my-path = 1", "")]
    public void Finds_the_folder_of_a_dependency(string line, string folder) =>
        Assert.Equal(folder, RustLanguageModule.DependencyFolder().Match(line).Groups["path"].Value);

    [Fact]
    public async Task A_build_does_not_come_back_to_the_callers_context()
    {
        _core.Answer(new FakeAnswer { Output = Json() });

        Assert.Empty((await new CallersContext().CheckAsync(() => BuildAsync(Create()))).Errors);
    }

    [Fact]
    public async Task A_dependency_next_to_the_workspace_is_found_from_the_copy()
    {
        File.WriteAllText(Manifest, "[package]\n[dependencies]\nnear = { path = \"../near\" }\nfar = { path = \"../../../far\" }\n");
        _core.Answer(new FakeAnswer { Output = Json() });

        await BuildAsync(Create());

        string far = Path.Combine(_root, "far").Replace('\\', '/');
        Assert.Equal($"[package]\n[dependencies]\nnear = {{ path = \"../near\" }}\nfar = {{ path = \"{far}\" }}\n", File.ReadAllText(Path.Combine(Package, "Cargo.toml")));
    }
}

using System.Diagnostics;
using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.JavaScript.Tests;

/// <summary><see cref="JavaScriptLanguageModule"/> with a fake engine.</summary>
public sealed class JavaScriptBuildTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-js-build-").FullName;
    private readonly FakeCommand _node = new();

    private string Project => Path.Combine(_root, "shop");

    private string Manifest => Path.Combine(Project, "package.json");

    public JavaScriptBuildTests()
    {
        Directory.CreateDirectory(Project);
        File.WriteAllText(Manifest, """{"name":"the-shop"}""");
        _node.Answer(new FakeAnswer { Output = Json(status: "Pending") });
    }

    public void Dispose()
    {
        _node.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static string Json(string status, string?[]? errors = null, object? checker = null)
    {
        var output = new Dictionary<string, object?>
        {
            ["mutants"] = new[]
            {
                new
                {
                    id = 1,
                    key = new string('a', 32),
                    mutatorId = "arith.plus-to-minus",
                    description = "a + b → a - b",
                    filePath = "src/shop.ts",
                    location = new { startLine = 1, startColumn = 2, endLine = 3, endColumn = 4, spanStart = 5, spanLength = 6 },
                    originalText = "a + b",
                    replacementText = "a - b",
                    status,
                },
            },
        };
        if (errors is not null)
        {
            output["errors"] = errors;
        }

        if (checker is not null)
        {
            output["checker"] = checker;
        }

        return JsonSerializer.Serialize(output);
    }

    private Task<MutationBuildResult> BuildAsync(JavaScriptLanguageModule module, string? project = null, MutationFilter? filter = null) =>
        module.BuildAsync(new MutationBuildRequest(project ?? Manifest, Path.Combine(_root, "out"), filter ?? MutationFilter.All), TestContext.Current.CancellationToken);

    private JavaScriptLanguageModule Create(string? checker = null) => new(new NodeEngine(_node.FilePath, "cli.mjs")) { Checker = checker };

    [Theory]
    [InlineData("package.json")]
    [InlineData("")]
    public async Task The_engine_finds_the_mutants_in_the_project_folder(string project)
    {
        JavaScriptLanguageModule module = Create();

        MutationBuildResult result = await BuildAsync(module, Path.Combine(Project, project).TrimEnd(Path.DirectorySeparatorChar), new MutationFilter { ExcludeFiles = ["x.ts"] });

        Assert.Empty(result.Errors);
        Assert.Equal(("the-shop", Manifest, "javascript", Project), (result.ProjectName, result.ProjectPath, result.Language, result.ArtifactPath));
        Mutant mutant = Assert.Single(result.Mutants);
        Assert.Equal((1, "a + b → a - b", MutantStatus.Pending, null), (mutant.Id, mutant.Description, mutant.Status, mutant.StatusReason));
        Assert.Equal(new SourceLocation(1, 2, 3, 4, 5, 6), mutant.Location);
        Assert.Equal(["analyze"], result.Timings.Phases.Select(p => p.Key));
        Assert.True(result.Timings.Phases[0].Value > TimeSpan.Zero);
        Assert.Null(module.LastCheck);
        FakeCall call = Assert.Single(_node.Calls);
        Assert.Equal(["cli.mjs", "instrument", "--root", Project, "--mutate", "!x.ts"], call.Arguments);
        Assert.EndsWith("shop", call.Directory, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_checkers_time_is_a_phase_of_its_own()
    {
        _node.Answer(new FakeAnswer { DelayMilliseconds = 500, Output = Json("CompileError", checker: new { version = "5.9.3", @checked = 1, rejected = 1, durationMs = 400 }) });
        JavaScriptLanguageModule module = Create("typescript");
        long start = Stopwatch.GetTimestamp();

        MutationBuildResult result = await BuildAsync(module);

        TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
        Assert.Equal(MutantStatus.CompileError, result.Mutants[0].Status);
        Assert.Equal(new TypeScriptCheck("5.9.3", 1, 1, 0, 0, 0, TimeSpan.FromMilliseconds(400)), module.LastCheck);
        Assert.Equal(["analyze", "typecheck"], result.Timings.Phases.Select(p => p.Key));
        Assert.Equal(TimeSpan.FromMilliseconds(400), result.Timings.Phases[1].Value);
        Assert.InRange(result.Timings.Phases[0].Value, TimeSpan.FromMilliseconds(90), elapsed - TimeSpan.FromMilliseconds(400));
        Assert.Equal(["--checker", "typescript"], _node.Calls[0].Arguments[^2..]);
    }

    [Fact]
    public async Task A_failing_engine_fails_the_build()
    {
        _node.Answer(new FakeAnswer { ExitCode = 1, Error = "no source files" });

        MutationBuildResult result = await BuildAsync(Create());

        Assert.Equal(["mutate-js instrument failed: no source files"], result.Errors);
        Assert.Empty(result.Mutants);
        Assert.Equal(("shop", Manifest, "javascript"), (result.ProjectName, result.ProjectPath, result.Language));
        Assert.Empty(result.Timings.Phases);
        Assert.Null(result.ArtifactPath);
    }

    [Fact]
    public async Task Files_that_do_not_parse_are_errors_beside_the_mutants_of_the_others()
    {
        _node.Answer(new FakeAnswer { Output = Json("Unknown", errors: ["src/a.ts: Unexpected token", null]) });

        MutationBuildResult result = await BuildAsync(Create());

        Assert.Equal(["src/a.ts: Unexpected token", ""], result.Errors);
        Assert.Equal(MutantStatus.Pending, Assert.Single(result.Mutants).Status);
    }

    [Theory]
    [InlineData("""{"version":"1.0.0"}""")]
    [InlineData("""{"name":""}""")]
    [InlineData("""{"name":null}""")]
    [InlineData("not json")]
    [InlineData(null)]
    public async Task Without_a_name_the_project_is_named_after_its_folder(string? package)
    {
        File.Delete(Manifest);
        if (package is not null)
        {
            File.WriteAllText(Manifest, package);
        }

        Assert.Equal("shop", (await BuildAsync(Create())).ProjectName);
    }

    [Fact]
    public void The_mutators_come_from_the_engine_once()
    {
        _node.Answer(new FakeAnswer { WhenArgument = "list-mutators", Output = "arith.plus-to-minus\ta + b → a - b\n\n  \nbool.negate\n" });
        JavaScriptLanguageModule module = Create();

        Assert.Equal(
            [new MutatorDescriptor("arith.plus-to-minus", "arith", "a + b → a - b"), new MutatorDescriptor("bool.negate", "bool", "bool.negate")],
            module.Mutators);
        Assert.Same(module.Mutators, module.Mutators);
        Assert.Single(_node.Calls);
    }

    [Fact]
    public Task A_request_is_required() =>
        Assert.ThrowsAsync<ArgumentNullException>("request", () => Create().BuildAsync(null!, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData("""{"mutants":[]}""")]
    [InlineData("""{"mutants":[],"checker":null}""")]
    public void A_run_without_a_checker_has_no_check(string json) => Assert.Null(JavaScriptLanguageModule.ParseCheck(json));

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"version":null,"checked":"many"}""")]
    public void What_the_checker_does_not_say_is_empty(string checker)
    {
        TypeScriptCheck? check = JavaScriptLanguageModule.ParseCheck($$"""{"checker":{{checker}}}""");

        Assert.Equal(new TypeScriptCheck("", 0, 0, 0, 0, 0, TimeSpan.Zero), check);
        Assert.Equal("TypeScript checker (typescript ): 0 of 0 mutants do not compile and are not tested; 0 checks in 0 files, 0 ms", check!.Summary);
    }

    [Fact]
    public async Task A_build_does_not_come_back_to_the_callers_context() =>
        (await new CallersContext().CheckAsync(() => BuildAsync(Create()))).Errors.ShouldBeEmpty();
}

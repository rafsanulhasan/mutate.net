using System.Text.Json;
using MutateNet.Compiled;
using MutateNet.Core;
using MutateNet.Cpp;
using MutateNet.Go;
using MutateNet.Java;
using MutateNet.JavaScript;
using MutateNet.Php;
using MutateNet.Python;
using MutateNet.Rust;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Cli.Tests;

/// <summary>The code coverage of projects in other languages than C# and F#: when it is measured, with what, and what is said without figures.</summary>
public sealed class LanguageCodeCoverageTests : IDisposable
{
    private readonly CliSandbox _cli = new();
    private readonly FakeCommand _tool = new(new FakeAnswer { ExitCode = 1, Error = "no\n   such  thing\n" });
    private readonly FakeCommand _core = new(new FakeAnswer { Output = """{ "errors": [], "mutants": [], "placed": {} }""" });

    public void Dispose()
    {
        _core.Dispose();
        _tool.Dispose();
        _cli.Dispose();
    }

    private void Go()
    {
        _cli.Write("go.mod", "module shop\n");
        _cli.Write("shop.go", "package shop\n");
        _cli.Host = _cli.Host with { Go = () => new GoEngine(_core.FilePath, _tool.FilePath) };
        _tool.Answer(new FakeAnswer { Output = "{}" });
        _cli.LanguageCoverage = (_, _) =>
        {
            var coverage = new CodeCoverage { HasBranches = false };
            coverage.AddLine("shop.go", 3, covered: true);
            coverage.AddMethod("shop.go", "3", covered: true);
            coverage.AddNote("No branches here.");
            return Task.FromResult(coverage);
        };
    }

    [Fact]
    public async Task The_report_has_the_figures_and_says_what_is_missing()
    {
        Go();

        (int exit, string output, string error) = await _cli.RunAsync("--reporter", "json", "--mutate", "shop.go");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("\nCode coverage: lines 100.0% (1/1) · branches not measured · methods 100.0% (1/1) (No branches here)\n", output, StringComparison.Ordinal);
        using JsonDocument report = JsonDocument.Parse(_cli.Read(".mutate/mutate-report.json"));
        Assert.Equal(1, report.RootElement.GetProperty("projects")[0].GetProperty("coverage").GetProperty("lines").GetProperty("covered").GetInt32());
        LanguageCoverageRequest request = Assert.Single(_cli.LanguageCoverageRequests);
        Assert.IsType<GoLanguageModule>(request.Module);
        Assert.Equal((_cli.PathOf("go.mod"), _cli.PathOf(".mutate"), null, null), (request.Project, request.OutputDirectory, request.TestFilter, request.JavaScript));
        Assert.Equal(["shop.go"], request.Filter.IncludeFiles);
        Assert.True(request.Built.IsCompletedSuccessfully);
    }

    [Theory]
    [InlineData("--no-code-coverage")]
    [InlineData("--no-test")]
    [InlineData(null)]
    public async Task Turned_off_nothing_is_measured(string? option)
    {
        Go();
        _cli.Write("mutate.json", option is null ? """{ "languages": { "go": { "codeCoverage": false } } }""" : "{}");

        (_, string output, _) = await _cli.RunAsync(["--reporter", "json", .. option is null ? [] : new[] { option }]);

        Assert.Empty(_cli.LanguageCoverageRequests);
        Assert.DoesNotContain("Code coverage", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_project_that_does_not_build_is_not_waited_for()
    {
        Go();
        _core.Answer(new FakeAnswer { Output = """{ "errors": ["shop.go:1: broken"], "mutants": [], "placed": {} }""" });
        bool built = true;
        _cli.LanguageCoverage = async (request, token) =>
        {
            try
            {
                await request.Built.WaitAsync(token);
            }
            catch (OperationCanceledException)
            {
                built = false;
                throw;
            }

            return new CodeCoverage();
        };

        (int exit, _, string error) = await _cli.RunAsync("--reporter", "json");

        Assert.Equal((1, false), (exit, built));
        Assert.Contains("broken", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_folder_of_the_measurement_is_deleted_unless_it_is_to_be_kept(bool keep)
    {
        Go();
        _cli.Write(".mutate/code-coverage/old.txt");
        _cli.LanguageCoverage = (request, _) =>
        {
            Assert.False(Directory.Exists(Path.Combine(request.OutputDirectory, "code-coverage")));
            Directory.CreateDirectory(Path.Combine(request.OutputDirectory, "code-coverage", "src"));
            return Task.FromResult(CodeCoverage.NotMeasured("Nothing."));
        };

        (_, string output, _) = await _cli.RunAsync(["--reporter", "json", .. keep ? new[] { "--keep-work" } : []]);

        Assert.Contains("\nCode coverage: not measured (Nothing)\n", output, StringComparison.Ordinal);
        Assert.Equal(keep, Directory.Exists(_cli.PathOf(".mutate", "code-coverage", "src")));
    }

    [Fact]
    public async Task JavaScript_tests_run_as_they_do_for_the_mutants()
    {
        _cli.Write("package.json", """{ "name": "shop" }""");
        _cli.Host = _cli.Host with { Node = _ => new NodeEngine(_core.FilePath, "cli.mjs") };

        await _cli.RunAsync("--reporter", "json", "--test-runner", "tap", "--test-files", "a.js", "--test-node-args", "-x");

        JavaScriptTestRunnerOptions options = Assert.Single(_cli.LanguageCoverageRequests).JavaScript!;
        Assert.Equal((_cli.Root, "tap", null), (options.ProjectDirectory, options.Runner, options.ExpectedMutants));
        Assert.Equal(["a.js"], options.TestFiles);
        Assert.Equal(["-x"], options.NodeArguments);
    }

    private Task<CodeCoverage> MeasureAsync(ILanguageModule module, Task? built = null, CancellationToken? token = null) => LanguageCodeCoverage.MeasureAsync(
        new LanguageCoverageRequest(
            module, _cli.Root, MutationFilter.All, null, _cli.PathOf(".mutate"), built ?? Task.CompletedTask,
            new JavaScriptTestRunnerOptions { Engine = new NodeEngine(_tool.FilePath, "cli.mjs"), ProjectDirectory = _cli.Root }),
        token ?? TestContext.Current.CancellationToken);

    private TreeEngine Tree => new(_core.FilePath);

    [Fact]
    public async Task Each_language_is_measured_with_its_own_tools()
    {
        _cli.Write("go.mod", "module shop\n");
        const string Failed = "Measuring the coverage failed: ";
        Assert.Equal(Failed + "the test runner gave no coverage (exit code 1): no such thing", await NoteAsync(new JavaScriptLanguageModule(new NodeEngine(_tool.FilePath, "cli.mjs"))));
        Assert.Equal(Failed + "go test -cover gave no figures: no such thing", await NoteAsync(new GoLanguageModule(new GoEngine(_core.FilePath, _tool.FilePath))));
        Assert.Equal("Python 3.12 or later is needed to measure coverage.", await NoteAsync(new PythonLanguageModule(new PythonEngine(_core.FilePath, _tool.FilePath))));
        Assert.StartsWith("PHP counts no lines itself", await NoteAsync(new PhpLanguageModule(new PhpEngine(Tree, _tool.FilePath))), StringComparison.Ordinal);
        File.Copy(_tool.FilePath, Path.Combine(Path.GetDirectoryName(_tool.FilePath)!, Platform.Executable("rustc", OperatingSystem.IsWindows())));
        Assert.StartsWith("Rust's coverage tools are not installed", await NoteAsync(new RustLanguageModule(new RustEngine(_core.FilePath, _tool.FilePath))), StringComparison.Ordinal);
        Assert.Equal("Coverage is measured on source code, not on compiled code.", await NoteAsync(new CompiledLanguageModule(new CompiledEngine(CompiledKind.Wasm, _core.FilePath), [])));

        async Task<string> NoteAsync(ILanguageModule module) => (await MeasureAsync(module)).ToReport().Note!;
    }

    [Fact]
    public async Task Rust_keeps_its_build_for_the_next_run()
    {
        string manifest = _cli.Write("shop/Cargo.toml");
        using FakeCommand cargo = FakeCommand.Tools(_cli.PathOf("cargo"), ["rustc"],
            new FakeAnswer { WhenArgument = "target-libdir", Output = _cli.PathOf("toolchain", "lib") },
            new FakeAnswer { WhenArgument = "metadata", Output = JsonSerializer.Serialize(new { workspace_root = _cli.PathOf("shop"), packages = new[] { new { name = "shop", manifest_path = manifest, targets = Array.Empty<string>() } } }) },
            new FakeAnswer { ExitCode = 1, Error = "broken" });
        using FakeCommand llvm = FakeCommand.Tools(_cli.PathOf("toolchain", "bin"), ["llvm-cov", "llvm-profdata"], new FakeAnswer());

        CodeCoverage coverage = await LanguageCodeCoverage.MeasureAsync(
            new LanguageCoverageRequest(new RustLanguageModule(new RustEngine(_core.FilePath, cargo.FilePath)), _cli.PathOf("shop"), MutationFilter.All, null, _cli.PathOf(".mutate"), Task.CompletedTask, null),
            TestContext.Current.CancellationToken);

        Assert.Multiple(
            () => coverage.ToReport().Note.ShouldBe("Measuring the coverage failed: The build with coverage failed: broken"),
            () => cargo.Calls[^1].Variables["CARGO_TARGET_DIR"].ShouldBe(_cli.PathOf(".mutate", "rust", "coverage-target")));
    }

    [Theory]
    [InlineData(300, "")]
    [InlineData(301, "...")]
    public async Task A_reason_of_300_characters_stays_whole(int length, string end)
    {
        string prefix = "the test runner gave no coverage (exit code 1): ";
        _tool.Answer(new FakeAnswer { ExitCode = 1, Error = new string('x', length - prefix.Length) });

        string note = (await MeasureAsync(new JavaScriptLanguageModule(new NodeEngine(_tool.FilePath, "cli.mjs")))).ToReport().Note!;

        note.ShouldBe($"Measuring the coverage failed: {prefix}{new string('x', 300 - prefix.Length)}{end}");
    }

    [Fact]
    public async Task A_long_reason_is_cut()
    {
        _tool.Answer(new FakeAnswer { ExitCode = 1, Error = new string('x', 1000) });

        string note = (await MeasureAsync(new JavaScriptLanguageModule(new NodeEngine(_tool.FilePath, "cli.mjs")))).ToReport().Note!;

        Assert.Equal("Measuring the coverage failed: ".Length + 303, note.Length);
        Assert.EndsWith("xxx...", note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Java_and_Cpp_wait_for_the_build()
    {
        var engine = new CppEngine(Tree, _tool.FilePath);
        using var stop = new CancellationTokenSource();
        Task java = MeasureAsync(new JavaLanguageModule(new JavaEngine(Tree, _tool.FilePath)), new TaskCompletionSource().Task, stop.Token);
        Task cpp = MeasureAsync(new CppLanguageModule(engine), token: stop.Token);

        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(java.IsCompleted || cpp.IsCompleted);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => java);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cpp);
        Assert.Empty(_tool.Starts);
    }
}

using System.Text.Json;
using MutateNet.Core;
using MutateNet.Cpp;
using MutateNet.Go;
using MutateNet.Java;
using MutateNet.JavaScript;
using MutateNet.Php;
using MutateNet.Python;
using MutateNet.Rust;
using MutateNet.Compiled;
using MutateNet.Testing;
using MutateNet.Tree;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>
/// The run command on JavaScript, Rust, Go and Python projects: the real language modules over fake engines and
/// compilers, and what the runners are then asked to do.
/// </summary>
public sealed class LanguageRunTests : IDisposable
{
    private readonly CliSandbox _cli = new();
    private readonly FakeCommand _core = new();
    private readonly FakeCommand _tool = new(new FakeAnswer());

    public LanguageRunTests() => _cli.Runner.Coverage = () => new CoverageResult([Test("a", 1, 2)], []);

    public void Dispose()
    {
        _core.Dispose();
        _tool.Dispose();
        _cli.Dispose();
    }

    /// <summary>What an engine prints: two mutants, and what the language adds.</summary>
    private static string Engine(string file, params (string Name, object Value)[] more)
    {
        var output = new Dictionary<string, object>
        {
            ["errors"] = Array.Empty<string>(),
            ["warnings"] = Array.Empty<string>(),
            ["mutants"] = Enumerable.Range(1, 2).Select(id => new
            {
                id,
                key = new string('a', 31) + id,
                mutatorId = "arith.plus-to-minus",
                description = "+ to -",
                filePath = file,
                location = new { startLine = 1, startColumn = 2, endLine = 3, endColumn = 4, spanStart = 5, spanLength = 6 },
                originalText = "a + b",
                replacementText = "a - b",
                status = "Pending",
                @static = false,
            }),
            ["placed"] = new Dictionary<string, int[][]>(),
        };
        foreach ((string name, object value) in more)
        {
            output[name] = value;
        }

        return JsonSerializer.Serialize(output);
    }

    private Func<T, ITestRunner> Capture<T>(List<T> options) => o =>
    {
        options.Add(o);
        return _cli.Runner;
    };

    private List<JavaScriptTestRunnerOptions> JavaScript(string? engineOutput = null)
    {
        _cli.Write("package.json", """{ "name": "shop" }""");
        _core.Answer(new FakeAnswer { Output = engineOutput ?? Engine("shop.js") });
        var options = new List<JavaScriptTestRunnerOptions>();
        _cli.Host = _cli.Host with { Node = _ => new NodeEngine(_core.FilePath, "cli.mjs"), JavaScriptRunner = Capture(options) };
        return options;
    }

    [Fact]
    public async Task JavaScript_gives_its_runner_the_defaults()
    {
        List<JavaScriptTestRunnerOptions> runners = JavaScript();

        (int exit, string output, string error) = await _cli.RunAsync("--reporter", "json", "--mutate", "!x.js");

        Assert.Equal((0, ""), (exit, error));
        Assert.StartsWith("JavaScript engine: Babel\nmutate.net V: loading package.json and placing mutants\nmutate.net V: testing 2 mutants with ", output, StringComparison.Ordinal);
        Assert.Contains("\nMutated project   ~\nReport            ~/.mutate/mutate-report.json\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("TypeScript", output, StringComparison.Ordinal);
        JavaScriptTestRunnerOptions options = Assert.Single(runners);
        Assert.Equal((_core.FilePath, _cli.Root, 2), (options.Engine.NodePath, options.ProjectDirectory, options.ExpectedMutants));
        Assert.Equal(["x.js"], options.Filter.ExcludeFiles);
        Assert.Equal((null, null, null), (options.Runner, options.RunnerConfig, options.Command));
        Assert.Empty(options.TestFiles);
        Assert.Empty(options.NodeArguments);
        // A warm Node.js process takes a core of its own, so there is never more than one per core.
        Assert.Equal((CliApp.DefaultConcurrency(csharp: false, 8), 8), (options.Concurrency, options.MaxConcurrency));
        Assert.Null(options.RunnerProblem!("mocha"));

        _cli.Write("components/core", "Add {0}.");
        Assert.Equal("This install of mutate.net has no Mocha support (component 'js-framework-mocha'). Add js-framework-mocha.", options.RunnerProblem("mocha"));
        Assert.Equal("This install of mutate.net has no Jest support (component 'js-runner-jest'). Add js-runner-jest.", options.RunnerProblem("jest"));
    }

    [Fact]
    public async Task JavaScript_test_options_come_from_the_command_line_or_the_config()
    {
        List<JavaScriptTestRunnerOptions> runners = JavaScript();
        _cli.Write("mutate.json", """
            { "testRunner": "Mocha", "testRunnerConfig": "a.json", "testFiles": ["a.js"], "testNodeArgs": ["--import tsx", "-x"], "jsEngine": "BABEL", "concurrency": 3 }
            """);

        await _cli.RunAsync("--reporter", "json", "--no-result-cache");
        await _cli.RunAsync("--reporter", "json", "--no-result-cache", "--test-runner", "TAP", "--test-runner-config", "b.json", "--test-files", "b.js", "--test-files", "c.js", "--test-node-args", "-y  -z", "--concurrency", "2");

        Assert.Equal([("mocha", "a.json", null, 3, null), ("tap", "b.json", null, 2, null)], runners.Select(r => (r.Runner, r.RunnerConfig, r.Command, r.Concurrency, r.MaxConcurrency)));
        Assert.Equal(["a.js"], runners[0].TestFiles);
        Assert.Equal(["--import", "tsx", "-x"], runners[0].NodeArguments);
        Assert.Equal(["b.js", "c.js"], runners[1].TestFiles);
        Assert.Equal(["-y", "-z"], runners[1].NodeArguments);
    }

    [Fact]
    public async Task A_test_command_selects_the_command_runner()
    {
        List<JavaScriptTestRunnerOptions> runners = JavaScript();

        await _cli.RunAsync("--reporter", "json", "--no-result-cache", "--test-command", "make test");
        _cli.Write("mutate.json", """{ "testCommand": "make all" }""");
        await _cli.RunAsync("--reporter", "json", "--no-result-cache");
        await _cli.RunAsync("--reporter", "json", "--no-result-cache", "--test-runner", "jest");
        await _cli.RunAsync("--reporter", "json", "--no-result-cache", "--test-command", "make test");

        Assert.Equal([("command", "make test"), ("command", "make all"), ("jest", "make all"), ("command", "make test")], runners.Select(r => (r.Runner, r.Command)));
    }

    [Fact]
    public async Task The_typescript_checker_is_passed_on_and_summed_up()
    {
        JavaScript(Engine("shop.ts", ("checker", new { version = "5.9.3", @checked = 2, rejected = 1, checks = 3, files = 4, durationMs = 50 })));

        (_, string output, _) = await _cli.RunAsync("--reporter", "json", "--ts-checker");
        await _cli.RunAsync("--reporter", "json", "--checker", "TypeScript");
        await _cli.RunAsync("--reporter", "json", "--checker", "None");
        _cli.Write("mutate.json", """{ "checker": "typescript" }""");
        await _cli.RunAsync("--reporter", "json");

        Assert.Contains("placing mutants\nTypeScript checker (typescript 5.9.3): 1 of 2 mutants do not compile and are not tested; 3 checks in 4 files, 50 ms\nmutate.net V: testing", output, StringComparison.Ordinal);
        Assert.Equal([true, true, false, true], _core.Calls.Where(c => !c.Arguments.Contains("--version")).Select(c => c.Arguments.Contains("--checker")));
    }

    [Fact]
    public async Task The_engine_name_is_asked_for_in_lower_case()
    {
        JavaScript();
        var asked = new List<string?>();
        _cli.Host = _cli.Host with { Node = name => { asked.Add(name); return new NodeEngine(_core.FilePath, "cli.mjs"); } };

        await _cli.RunAsync("--no-test", "--js-engine", "Rust");
        await _cli.RunAsync("--no-test");

        Assert.Equal(["rust", null], asked);
    }

    [Theory]
    [InlineData("--test-runner", "Ava", "Unknown test runner 'ava'. Use vitest, jest, mocha, jasmine, karma, cucumber, tap or command.")]
    [InlineData("--js-engine", "V8", "Unknown JavaScript engine 'v8'. Use rust or babel.")]
    [InlineData("--checker", "Flow", "Unknown checker 'flow'. Use typescript or none.")]
    [InlineData("--python-coverage", "Trace", "Unknown Python coverage mode 'trace'. Use switch or monitoring.")]
    [InlineData("--il", "Some", "Unknown IL mutation mode 'some'. Use off, generated or all.")]
    [InlineData("--bytecode", "Some", "Unknown bytecode mutation mode 'some'. Use off, generated or all.")]
    public async Task An_unknown_choice_is_a_usage_error(string option, string value, string message)
    {
        JavaScript();

        Assert.Equal((2, "", message + "\n"), await _cli.RunAsync(option, value));
        Assert.Empty(_core.Calls);
    }

    [Fact]
    public async Task Run_settings_are_for_dotnet_only()
    {
        JavaScript();
        _cli.Write("a.runsettings", "<RunSettings />");

        (int exit, string output, _) = await _cli.RunAsync("--runsettings", "a.runsettings");

        Assert.Multiple(
            () => exit.ShouldBe(0),
            () => output.ShouldContain("note: --runsettings applies to C# and F# projects only.\n", Case.Sensitive));
    }

    [Fact]
    public async Task The_choices_come_from_the_config_too()
    {
        JavaScript();
        foreach ((string key, string message) in ((string, string)[])
        [
            ("testRunner", "Unknown test runner 'x'."), ("jsEngine", "Unknown JavaScript engine 'x'."), ("checker", "Unknown checker 'x'."),
            ("pythonCoverage", "Unknown Python coverage mode 'x'."), ("ilMutation", "Unknown IL mutation mode 'x'."),
            ("bytecodeMutation", "Unknown bytecode mutation mode 'x'."),
        ])
        {
            _cli.Write("mutate.json", $$"""{ "{{key}}": "X" }""");
            Assert.StartsWith(message, (await _cli.RunAsync()).Error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Rust_runs_the_test_binaries_of_the_copied_package()
    {
        string manifest = _cli.Write("shop/Cargo.toml", "[package]\n");
        string library = _cli.Write("shop/src/lib.rs", "fn f() {}\n");
        string package = _cli.PathOf("out", "rust", "src");
        _core.Answer(new FakeAnswer { Output = Engine("src/lib.rs") });
        _tool.Answer(
            new FakeAnswer
            {
                WhenArgument = "metadata",
                Output = JsonSerializer.Serialize(new
                {
                    workspace_root = _cli.PathOf("shop"),
                    packages = new[] { new { name = "shop", manifest_path = manifest, targets = new[] { new { kind = new[] { "lib" }, src_path = library } } } },
                }),
            },
            new FakeAnswer
            {
                Output = JsonSerializer.Serialize(new
                {
                    reason = "compiler-artifact",
                    manifest_path = Path.Combine(package, "Cargo.toml"),
                    target = new { name = "shop", kind = new[] { "lib" } },
                    profile = new { test = true },
                    executable = "/t/shop",
                }),
            });
        var runners = new List<RustTestRunnerOptions>();
        _cli.Host = _cli.Host with { Rust = () => new RustEngine(_core.FilePath, _tool.FilePath), RustRunner = Capture(runners) };

        (int exit, string output, string error) = await _cli.RunAsync("--project", "shop", "--output", "out", "--reporter", "json", "--test-filter", "Name=A");

        Assert.Equal((0, ""), (exit, error));
        Assert.StartsWith("note: --test-filter applies to C#, F#, Java, C, C++ and PHP projects only; this project runs all its tests.\nmutate.net V: loading Cargo.toml", output, StringComparison.Ordinal);
        RustTestRunnerOptions options = Assert.Single(runners);
        Assert.Equal([new TestBinary("shop", "lib", "/t/shop")], options.Binaries);
        Assert.Equal((package, _cli.PathOf("out", "rust", "coverage")), (options.PackageDirectory.TrimEnd(Path.DirectorySeparatorChar), options.CoverageDirectory));
    }

    [Fact]
    public async Task Php_runs_the_tests_of_the_copy()
    {
        _cli.Write("shop/composer.json", """{ "name": "my/shop", "config": { "vendor-dir": "lib" } }""");
        _cli.Write("shop/a.php", "<?php 1 + 2;");
        _cli.Write("shop/lib/autoload.php");
        _cli.Write("shop/lib/phpunit/phpunit/x");
        _core.Answer(new FakeAnswer { Output = Engine("a.php") });
        _tool.Answer(new FakeAnswer { Output = "[]" });
        var runners = new List<PhpTestRunnerOptions>();
        _cli.Host = _cli.Host with { Php = () => new PhpEngine(new TreeEngine(_core.FilePath), _tool.FilePath), PhpRunner = Capture(runners) };

        (int exit, string output, string error) = await _cli.RunAsync("--project", "shop", "--output", "out", "--reporter", "json", "--test-filter", "Name=A");

        PhpTestRunnerOptions options = runners.ShouldHaveSingleItem();
        Assert.Multiple(
            () => (exit, error).ShouldBe((0, "")),
            () => output.ShouldStartWith("mutate.net V: loading composer.json", Case.Sensitive),
            () => options.Engine.PhpPath.ShouldBe(_tool.FilePath),
            () => (options.SandboxDirectory, options.RuntimeDirectory, options.AutoloadFile).ShouldBe((_cli.PathOf("out", "php", "src"), _cli.PathOf("out", "php", "runtime"), "lib/autoload.php")),
            () => options.TestFilter.ShouldNotBeNull());
    }

    [Fact]
    public async Task Cpp_runs_the_tests_of_CTest_with_the_given_variables()
    {
        _cli.Write("shop/CMakeLists.txt", "project(shop)\n");
        _cli.Write("shop/a.cpp", "int f() { return 1 + 2; }\n");
        Directory.CreateDirectory(_cli.PathOf("out", "cpp", "build", "CMakeFiles"));
        _core.Answer(new FakeAnswer { Output = Engine("a.cpp") });
        _tool.Answer(
            new FakeAnswer { WhenArgument = "-S", FilePath = _cli.PathOf("out", "cpp", "build", "CMakeCache.txt"), FileText = "CMAKE_PROJECT_NAME:STATIC=shop\n" },
            new FakeAnswer { WhenArgument = "--show-only=json-v1", Output = """{"tests":[{"name":"t","command":["/b/t"]}]}""" },
            new FakeAnswer { WhenArgument = "--build" });
        var engine = new CppEngine(new TreeEngine(_core.FilePath), _tool.FilePath);
        // CTest is next to CMake.
        File.Copy(_tool.FilePath, engine.CTestPath);
        var runners = new List<CppTestRunnerOptions>();
        _cli.Host = _cli.Host with { Cpp = () => engine, CppRunner = Capture(runners) };

        (int exit, string output, string error) = await _cli.RunAsync("--project", "shop", "--output", "out", "--reporter", "json", "--test-filter", "Name=A", "--property", "SHOP=1", "--concurrency", "3");

        CppTestRunnerOptions options = runners.ShouldHaveSingleItem();
        Assert.Multiple(
            () => (exit, error).ShouldBe((0, "")),
            () => output.ShouldStartWith("mutate.net V: loading CMakeLists.txt", Case.Sensitive),
            () => _tool.Calls[0].Arguments.ShouldContain("-DSHOP=1"),
            () => options.Setup.Tests.ShouldHaveSingleItem().Name.ShouldBe("t"),
            () => (options.CoverageDirectory, options.Concurrency).ShouldBe((_cli.PathOf("out", "cpp", "coverage"), 3)),
            () => options.TestFilter.ShouldNotBeNull());
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("generated", 3)]
    public async Task Java_runs_its_tests_and_says_what_is_in_the_bytecode(string? bytecode, int inClasses)
    {
        _cli.Write("shop/pom.xml", "<project><artifactId>shop</artifactId></project>");
        _cli.Write("shop/src/main/java/A.java", "class A {}\n");
        Directory.CreateDirectory(_cli.PathOf("shop", "target", "classes"));
        _cli.Write("shop/src/main/kotlin/B.kt", "val x = a + b\nval y = a + b\n");
        _cli.Write("shop/src/main/kotlin/C.kt", "val x = a + b\n");
        string work = _cli.PathOf("out", "java");
        string bytecodeRequest = Path.Combine(work, "harness", "bytecode.txt");
        using var maven = new FakeCommand(
            new FakeAnswer { WhenArgument = "test-compile", FilePath = Path.Combine(work, "classpath.txt"), FileText = $"junit-jupiter-engine-5.11.4.jar{Path.PathSeparator}junit-platform-launcher-1.11.4.jar\n" },
            new FakeAnswer { FilePath = Path.Combine(work, "bytecode", "classpath.txt"), FileText = "asm.jar\n" });
        _cli.Write(OperatingSystem.IsWindows() ? "shop/mvnw.cmd" : "shop/mvnw", OperatingSystem.IsWindows() ? $"@\"{maven.FilePath}\" %*\r\n" : $"exec '{maven.FilePath}' \"$@\"\n");
        _core.Answer(new FakeAnswer { Output = Engine("src/main/java/A.java") });
        _tool.Answer(
            new FakeAnswer
            {
                WhenArgument = bytecodeRequest,
                FilePath = Path.Combine(work, "harness", "bytecode-mutants.txt"),
                FileText = string.Concat(new (string File, int Start)[] { ("B.kt", 8), ("B.kt", 22), ("C.kt", 8) }.Select((m, i) => $"{i + 3}\tbytecode.arith.add-to-sub\tsrc/main/kotlin/{m.File}\t{m.Start}\t5\t0\ta + b\ta - b\tm()\n")),
            },
            new FakeAnswer { WhenArgument = "-Duser.language=en", Output = "@@mutate ready 21.0\n", Replies = [new FakeReply { Output = "@@mutate ok\n" }] });
        // The coverage's tools come from the project's repositories; there are none here.
        string tools = "";
        if (bytecode is null)
        {
            _cli.LanguageCoverage = async (request, token) =>
            {
                CodeCoverage coverage = await LanguageCodeCoverage.MeasureAsync(request, token);
                tools = string.Join('\n', maven.Calls[^1].Arguments);
                return coverage;
            };
        }

        var runners = new List<JavaTestRunnerOptions>();
        _cli.Host = _cli.Host with { Java = () => new JavaEngine(new TreeEngine(_core.FilePath), _tool.FilePath), JavaRunner = Capture(runners) };

        (int exit, string output, string error) = await _cli.RunAsync(["--project", "shop", "--output", "out", "--reporter", "json", "--test-filter", "Name=A", .. bytecode is null ? [] : (string[])["--bytecode", bytecode]]);

        Assert.Multiple(
            () => (exit, error).ShouldBe((0, "")),
            () => output.ShouldStartWith("mutate.net V: loading pom.xml", Case.Sensitive),
            () => (runners.ShouldHaveSingleItem().WorkDirectory, runners[0].Engine.JavaPath, runners[0].Setup.Directory).ShouldBe((Path.Combine(work, "run"), _tool.FilePath, _cli.PathOf("shop"))),
            () => runners[0].TestFilter.ShouldNotBeNull(),
            () => tools.Contains(Path.Combine(work, "coverage-tools"), StringComparison.Ordinal).ShouldBe(bytecode is null, tools),
            () => output.Contains($"Bytecode mutation ({bytecode}): {inClasses} mutants in 2 files\n", StringComparison.Ordinal).ShouldBe(bytecode is not null),
            () => output.Contains("Bytecode mutation", StringComparison.Ordinal).ShouldBe(bytecode is not null));
    }

    [Fact]
    public async Task Bytecode_is_only_Javas()
    {
        JavaScript();

        (_, string output, _) = await _cli.RunAsync("--reporter", "json", "--bytecode", "all");

        output.ShouldNotContain("Bytecode");
    }

    [Fact]
    public async Task Tests_of_other_languages_have_the_usual_time()
    {
        JavaScript();

        await _cli.RunAsync("--reporter", "json");

        TimeSpan limit = CliApp.ParseRunOptions(CommandLine.Parse([]), new MutateConfig(), _cli.Root, out _)!.ForRun(false, null, null, null, new RunCompletion(), browserTests: true).TimeoutBase;
        _cli.Runner.Runs.ShouldAllBe(r => r.Timeout < limit);
        // Nothing of it is a .NET assembly.
        _cli.Precompiled.ShouldBeEmpty();
    }

    [Fact]
    public async Task Modules_may_belong_to_a_test_project()
    {
        _cli.Write("tests/Shop.Tests/Shop.Tests.csproj", """<Project><ItemGroup><PackageReference Include="xunit.v3" /></ItemGroup></Project>""");
        _cli.Write("shop.wasm");
        _core.Answer(new FakeAnswer { Output = Engine("shop.c", ("modules", new[] { "/out/0.wasm" }), ("warnings", Array.Empty<string>())) });
        _cli.Host = _cli.Host with { Compiled = kind => new CompiledEngine(kind, _core.FilePath) };

        (int exit, string output, string error) = await _cli.RunAsync("--project", "tests/Shop.Tests", "--wasm", "shop.wasm", "--reporter", "json");

        Assert.Multiple(
            () => (exit, error).ShouldBe((0, "")),
            () => output.ShouldNotContain("is a test project"));
    }

    [Fact]
    public async Task Modules_run_with_the_folder_of_the_project_as_their_sources()
    {
        _cli.Write("shop/Cargo.toml", "[package]\n");
        string unit = _cli.Write("shop/target/unit-0123456789abcdef.wasm");
        string other = _cli.Write("other.wasm");
        _core.Answer(new FakeAnswer { Output = Engine("src/lib.rs", ("modules", new[] { "/out/0.wasm", "/out/1.wasm" }), ("warnings", Array.Empty<string>())) });
        var runners = new List<CompiledTestRunnerOptions>();
        _cli.Host = _cli.Host with { Compiled = kind => new CompiledEngine(kind, _core.FilePath), CompiledRunner = Capture(runners) };

        (int exit, string output, string error) = await _cli.RunAsync("--project", "shop", "--wasm", "shop/target/**/*.wasm", "--wasm", "other.wasm", "--wasm", unit, "--output", "out", "--reporter", "json");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("loading Cargo.toml", output, StringComparison.Ordinal);
        CompiledTestRunnerOptions options = Assert.Single(runners);
        Assert.Equal([unit, other], options.Modules);
        Assert.Equal(["/out/0.wasm", "/out/1.wasm"], options.MutatedModules);
        // One test per core: they never wait.
        Assert.Equal((_cli.PathOf("shop"), 8), (options.ProjectDirectory, options.Concurrency));
    }

    [Theory]
    [InlineData(null, 20)]
    [InlineData("3", 3)]
    public async Task Compiled_code_uses_every_core_unless_told_how_many(string? concurrency, int expected)
    {
        string module = _cli.Write("app.wasm");
        _core.Answer(new FakeAnswer { Output = Engine("src/lib.rs", ("modules", new[] { "/out/0.wasm" }), ("warnings", Array.Empty<string>())) });
        var runners = new List<CompiledTestRunnerOptions>();
        _cli.Host = _cli.Host with { Processors = 20, Compiled = kind => new CompiledEngine(kind, _core.FilePath), CompiledRunner = Capture(runners) };

        await _cli.RunAsync(["--wasm", module, "--reporter", "json", .. concurrency is null ? [] : (string[])["--concurrency", concurrency]]);

        runners.ShouldHaveSingleItem().Concurrency.ShouldBe(expected);
    }

    [Fact]
    public async Task A_solution_on_the_command_line_wins_over_the_modules_of_the_config()
    {
        _cli.Write("mutate.json", """{ "wasm": ["app.wasm"] }""");
        _cli.Write("app.wasm");

        Assert.Equal((2, "", "Solution not found: ~/App.slnx\n"), await _cli.RunAsync("--solution", "App.slnx"));
        // Only compiled code is limited to one project.
        (await _cli.RunAsync("--solution", "App.slnx", "--project", "a", "--project", "b")).Error.ShouldNotContain("Compiled code");
    }

    [Fact]
    public async Task Modules_in_the_config_need_no_project_file()
    {
        _cli.Write("app/mutate.json", """{ "wasm": ["build/app.wasm"], "project": "." }""");
        string module = _cli.Write("app/build/app.wasm");
        _cli.Write("App.slnx", "<Solution />");
        _core.Answer(new FakeAnswer { Output = Engine("src/lib.rs", ("modules", new[] { "/out/0.wasm" }), ("warnings", Array.Empty<string>())) });
        var runners = new List<CompiledTestRunnerOptions>();
        _cli.Host = _cli.Host with { Compiled = kind => new CompiledEngine(kind, _core.FilePath), CompiledRunner = Capture(runners) };

        (int exit, string output, string error) = await _cli.RunAsync("--config", "app/mutate.json", "--reporter", "json");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("loading app.wasm", output, StringComparison.Ordinal);
        CompiledTestRunnerOptions options = Assert.Single(runners);
        Assert.Equal([module], options.Modules);
        Assert.Equal(_cli.PathOf("app"), options.ProjectDirectory);
    }

    [Fact]
    public async Task Programs_on_the_command_line_replace_the_modules_of_the_config()
    {
        _cli.Write("mutate.json", """{ "wasm": ["app.wasm"], "native": ["other"] }""");
        string program = _cli.Write("build/shop-test");
        _core.Answer(new FakeAnswer { Output = Engine("src/shop.c", ("modules", new[] { "/out/0.json" }), ("warnings", Array.Empty<string>())) });
        var kinds = new List<CompiledKind>();
        var runners = new List<CompiledTestRunnerOptions>();
        _cli.Host = _cli.Host with
        {
            Compiled = kind =>
            {
                kinds.Add(kind);
                return new CompiledEngine(kind, _core.FilePath);
            },
            CompiledRunner = Capture(runners),
        };

        (int exit, string output, string error) = await _cli.RunAsync("--native", "build/shop-test", "--reporter", "json");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("loading shop-test", output, StringComparison.Ordinal);
        Assert.Equal([CompiledKind.Native], kinds);
        Assert.Equal([program], Assert.Single(runners).Modules);

        // The config names two kinds, and one run mutates one.
        _cli.Write("app.wasm");
        _cli.Write("other");
        Assert.Equal((2, "", "Give --wasm or --native, not both.\n"), await _cli.RunAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_LLVM_run_is_given_the_build_command(bool fromConfig)
    {
        _core.Answer(new FakeAnswer { Output = Engine("src/shop.c", ("modules", new[] { "/out/0.json" }), ("programs", new[] { "/built/tests" }), ("warnings", Array.Empty<string>())) });
        var runners = new List<CompiledTestRunnerOptions>();
        _cli.Host = _cli.Host with { Compiled = kind => new CompiledEngine(kind, _core.FilePath), CompiledRunner = Capture(runners) };
        string[] arguments = ["--llvm", "make -B tests", "--llvm-program", "build/tests"];
        if (fromConfig)
        {
            _cli.Write("mutate.json", """{ "llvm": "make -B tests", "llvmProgram": ["build/tests"] }""");
            arguments = [];
        }

        (int exit, string output, string error) = await _cli.RunAsync([.. arguments, "--reporter", "json"]);

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("running make -B tests and placing mutants", output, StringComparison.Ordinal);
        Assert.Equal(["--build", "make -B tests", "--program", "build/tests"], _core.Calls[0].Arguments[5..9]);
        CompiledTestRunnerOptions options = Assert.Single(runners);
        Assert.Equal((CompiledKind.Llvm, "/built/tests", "/out/0.json"), (options.Engine.Kind, Assert.Single(options.Modules), Assert.Single(options.MutatedModules)));
        using (JsonDocument report = JsonDocument.Parse(_cli.Read(".mutate/mutate-report.json")))
        {
            Assert.Equal(_cli.PathOf("build"), report.RootElement.GetProperty("projects")[0].GetProperty("path").GetString());
        }

        Assert.Equal((2, "", "Give --native or --llvm, not both.\n"), await _cli.RunAsync("--llvm", "make", "--native", _cli.Write("shop")));
    }

    [Fact]
    public async Task Modules_that_are_missing_or_come_with_a_solution_are_usage_errors()
    {
        string module = _cli.Write("a.wasm");
        Assert.Equal((2, "", "WebAssembly module not found: ~/b/*.wasm\n"), await _cli.RunAsync("--wasm", module, "--wasm", "b/*.wasm", "--wasm", "c.wasm"));
        Assert.Equal((2, "", "Give --wasm or --solution, not both.\n"), await _cli.RunAsync("--wasm", module, "--solution", "App.slnx"));
        Assert.Equal((2, "", "Give --wasm or --native, not both.\n"), await _cli.RunAsync("--wasm", module, "--native", module));
        Assert.Equal((2, "", "Program not found: ~/shop\n"), await _cli.RunAsync("--native", "shop"));
        Assert.Equal((2, "", "Project not found: ~/missing\n"), await _cli.RunAsync("--wasm", module, "--project", "missing"));
        _cli.Write("components/core", "Add {0}.");
        Assert.Equal((1, "", "This install of mutate.net has no WebAssembly support (component 'wasm'). Add wasm.\n"), await _cli.RunAsync("--wasm", module));
    }

    [Fact]
    public async Task Go_runs_the_test_binaries_of_the_packages()
    {
        _cli.Write("go.mod", "module example.com/shop\n");
        _cli.Write("shop.go", "package shop\n");
        _core.Answer(new FakeAnswer { Output = Engine("shop.go", ("packages", new[] { new { importPath = "example.com/shop", dir = ".", hasTests = true } })) });
        var runners = new List<GoTestRunnerOptions>();
        var engine = new GoEngine(_core.FilePath, _tool.FilePath);
        _cli.Host = _cli.Host with { Go = () => engine, GoRunner = Capture(runners) };

        (int exit, string output, string error) = await _cli.RunAsync("--reporter", "json", "--concurrency", "3");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("testing 2 mutants with 3 host(s) per test project\n", output, StringComparison.Ordinal);
        GoTestRunnerOptions options = Assert.Single(runners);
        Assert.Equal((engine, _cli.PathOf(".mutate", "go", "coverage"), 3), (options.Engine, options.CoverageDirectory, options.Concurrency));
        Assert.Equal("example.com/shop", Assert.Single(options.Binaries).ImportPath);
    }

    [Theory]
    [InlineData(null, null, PythonCoverageMode.Monitoring)]
    [InlineData("Switch", null, PythonCoverageMode.Switch)]
    [InlineData("monitoring", "switch", PythonCoverageMode.Monitoring)]
    [InlineData(null, "switch", PythonCoverageMode.Switch)]
    public async Task Python_runs_pytest_on_the_copy(string? option, string? config, PythonCoverageMode mode)
    {
        _cli.Write("shop/pyproject.toml", "[project]\nname = \"shop\"\n");
        _cli.Write("shop/shop.py", "a = 1\n");
        _core.Answer(new FakeAnswer { Output = Engine("shop.py") });
        _cli.Write("mutate.json", config is null ? "{}" : $$"""{ "pythonCoverage": "{{config}}" }""");
        var runners = new List<PythonTestRunnerOptions>();
        var folders = new List<string>();
        var engine = new PythonEngine(_core.FilePath, _tool.FilePath);
        _cli.Host = _cli.Host with { Python = folder => { folders.Add(folder); return engine; }, PythonRunner = Capture(runners) };

        (int exit, string output, string error) = await _cli.RunAsync(["--project", "shop/pyproject.toml", "--reporter", "json", "--concurrency", "3", "--timeout-factor", "4", .. option is null ? [] : (string[])["--python-coverage", option]]);

        Assert.True((exit, error) == (0, ""), output + error);
        Assert.Equal([_cli.PathOf("shop")], folders);
        PythonTestRunnerOptions options = Assert.Single(runners);
        string python = _cli.PathOf(".mutate", "python");
        Assert.Equal((engine, mode, 3, 4.0), (options.Engine, options.CoverageMode, options.Concurrency, options.TimeoutFactor));
        Assert.Equal(
            (Path.Combine(python, "src"), Path.Combine(python, "runtime"), Path.Combine(python, "coverage.json"), _cli.PathOf("shop"), Path.Combine(python, "runtime", "mutants.json")),
            (options.SandboxDirectory, options.RuntimeDirectory, options.CoverageFile, options.ProjectRoot, options.MutantMapFile));
    }

    [Fact]
    public void Python_says_how_it_collected_coverage()
    {
        Assert.Equal("Python coverage: switch", CliApp.PythonCoverageLine(PythonCoverageMode.Switch, 1.5));
        Assert.Equal("Python coverage: monitoring; instrumented code ran 1.50x the plain time in calibration", CliApp.PythonCoverageLine(PythonCoverageMode.Monitoring, 1.5));
    }
}

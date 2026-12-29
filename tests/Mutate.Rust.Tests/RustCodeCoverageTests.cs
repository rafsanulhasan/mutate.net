using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Rust.Tests;

/// <summary>The code coverage of a Rust package, on tests/fixtures/rust-calculator with the real cargo, and with a fake one.</summary>
public sealed class RustCodeCoverageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-rust-coverage-").FullName;

    /// <summary>What llvm-cov writes for functions that ran, by the line they start at.</summary>
    private static string Functions(params (string File, int Line)[] functions) => JsonSerializer.Serialize(new
    {
        data = new[] { new { files = Array.Empty<string>(), functions = functions.Select(f => new { count = 1, filenames = new[] { f.File }, regions = new[] { new[] { f.Line, 1, f.Line + 1, 2, 1, 0, 0, 0 } } }) } },
    });

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Lines_and_functions_are_those_the_tests_run()
    {
        RustEngine engine;
        try
        {
            engine = RustEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        ReportCoverage report = (await RustCodeCoverage.MeasureAsync(
            engine, HandEdits.Fixture("rust-calculator"), MutationFilter.All, Path.Combine(_root, "work"), Path.Combine(_root, "target"), TestContext.Current.CancellationToken)).ToReport();

        Assert.SkipWhen(report.Note == RustCodeCoverage.NoTools, RustCodeCoverage.NoTools);
        Assert.Equal("lines 94.1% (48/51) · branches not measured · methods 100.0% (9/9)", report.Text());
        Assert.Equal(RustCodeCoverage.NoBranches, report.Note);
        Assert.Equal(["33", "55-56"], Assert.Single(report.Files!).UncoveredLines);
        // Nothing is written into the project.
        Assert.True(Directory.Exists(Path.Combine(_root, "target", "debug")));

        string shop = Path.Combine(_root, "shop");
        Directory.CreateDirectory(Path.Combine(shop, "src"));
        await File.WriteAllTextAsync(Path.Combine(shop, "Cargo.toml"), "[package]\nname = \"shop\"\nversion = \"0.1.0\"\nedition = \"2021\"\n", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(shop, "src", "lib.rs"),
            """
            pub fn run(n: i32) -> i32 {
                let none: Vec<i32> = vec![];
                let sum: i32 = none.iter().map(|x| x + 1).sum(); let twice = |x: i32| x * 2;
                sum + twice(n)
            }

            #[test]
            fn runs() {
                assert_eq!(run(1), 2);
            }
            """,
            TestContext.Current.CancellationToken);

        ReportFileCoverage closures = (await RustCodeCoverage.MeasureAsync(
            engine, shop, MutationFilter.All, Path.Combine(_root, "work2"), Path.Combine(_root, "target2"), TestContext.Current.CancellationToken)).ToReport().Files!.ShouldHaveSingleItem();

        // Of the two closures of line 3 the first never ran.
        Assert.Multiple(
            () => closures.Methods.ShouldBe(new CoverageFigure(2, 3)),
            () => closures.UncoveredLines.ShouldBeEmpty(),
            () => closures.PartlyCoveredLines.ShouldBe(["3"]));
    }

    [Theory]
    [InlineData(1, "")]
    [InlineData(0, "/no/such/toolchain/lib")]
    public async Task Without_the_tools_the_report_says_how_to_get_them(int exitCode, string folder)
    {
        using var cargo = new FakeCommand(new FakeAnswer { ExitCode = exitCode, Output = folder });
        // The compiler is looked for next to cargo.
        File.Copy(cargo.FilePath, Path.Combine(Path.GetDirectoryName(cargo.FilePath)!, Platform.Executable("rustc", OperatingSystem.IsWindows())));

        CodeCoverage coverage = await RustCodeCoverage.MeasureAsync(
            new RustEngine("core", cargo.FilePath), HandEdits.Fixture("rust-calculator"), MutationFilter.All, _root, _root, TestContext.Current.CancellationToken);

        Assert.Equal(RustCodeCoverage.NoTools, coverage.ToReport().Note);
        Assert.Equal(["--print", "target-libdir"], Assert.Single(cargo.Calls).Arguments);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(101, "cargo metadata failed: no workspace")]
    public async Task A_package_without_tests_has_no_figures(int exitCode, string? error)
    {
        string package = Path.Combine(_root, "package"), bin = Path.Combine(_root, "toolchain", "bin");
        Directory.CreateDirectory(package);
        Directory.CreateDirectory(bin);
        string manifest = Path.Combine(package, RustLanguageModule.ProjectFileName);
        await File.WriteAllTextAsync(manifest, "[package]\nname = \"a\"\n", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(LlvmCoverage.Tool(bin, "llvm-cov"), "", TestContext.Current.CancellationToken);
        using var cargo = new FakeCommand(
            new FakeAnswer { WhenArgument = "target-libdir", Output = Path.Combine(_root, "toolchain", "lib") },
            new FakeAnswer
            {
                WhenArgument = "metadata",
                ExitCode = exitCode,
                Error = "no workspace\n",
                Output = JsonSerializer.Serialize(new { workspace_root = package, target_directory = "t", packages = new[] { new { name = "a", manifest_path = manifest, targets = Array.Empty<string>() } } }),
            },
            new FakeAnswer());
        File.Copy(cargo.FilePath, Path.Combine(Path.GetDirectoryName(cargo.FilePath)!, Platform.Executable("rustc", OperatingSystem.IsWindows())));

        Task<CodeCoverage> measuring = RustCodeCoverage.MeasureAsync(
            new RustEngine("core", cargo.FilePath), manifest, MutationFilter.All, Path.Combine(_root, "work"), Path.Combine(_root, "target"), TestContext.Current.CancellationToken);

        if (error is null)
        {
            (await measuring).ToReport().Note.ShouldBe("No test of the package ran.");
            File.Exists(Path.Combine(_root, "work", "src", RustLanguageModule.ProjectFileName)).ShouldBeTrue();
        }
        else
        {
            (await Should.ThrowAsync<InvalidOperationException>(() => measuring)).Message.ShouldBe(error);
        }
    }

    [Theory]
    [InlineData(null, "-C instrument-coverage --cap-lints=allow")]
    [InlineData("-g", "-g -C instrument-coverage --cap-lints=allow")]
    public async Task Cargo_builds_a_copy_with_counters_and_runs_its_tests_once(string? flags, string expectedFlags)
    {
        string package = Path.Combine(_root, "ws", "shop"), work = Path.Combine(_root, "work"), target = Path.Combine(_root, "target"), copy = Path.Combine(work, "src", "shop");
        Directory.CreateDirectory(package);
        string manifest = Path.Combine(package, RustLanguageModule.ProjectFileName);
        await File.WriteAllTextAsync(manifest, "", TestContext.Current.CancellationToken);
        using FakeCommand cargo = FakeCommand.Tools(Path.Combine(_root, "cargo"), ["rustc"],
            new FakeAnswer { WhenArgument = "target-libdir", Output = Path.Combine(_root, "toolchain", "lib") + "\n" },
            new FakeAnswer { WhenArgument = "metadata", Output = JsonSerializer.Serialize(new { workspace_root = Path.Combine(_root, "ws"), packages = new[] { new { name = "shop", manifest_path = manifest, targets = Array.Empty<string>() } } }) },
            new FakeAnswer { WhenArgument = "--no-run", Output = """{"reason":"compiler-artifact","executable":"/t/shop-1"}""" },
            // Tests that fail have counts too.
            new FakeAnswer { WhenArgument = "--no-fail-fast", FilePath = Path.Combine(work, "counts", "%p-%m.profraw"), FileText = "counts", ExitCode = 101 });
        using FakeCommand llvm = FakeCommand.Tools(Path.Combine(_root, "toolchain", "bin"), ["llvm-cov", "llvm-profdata"],
            new FakeAnswer { WhenArgument = "--format=lcov", Output = $"SF:{Path.Combine(copy, "src", "lib.rs")}\nDA:1,1\nDA:2,0\nend_of_record\n" },
            new FakeAnswer { WhenArgument = "export", Output = Functions((Path.Combine(copy, "src", "lib.rs"), 1)) },
            new FakeAnswer());
        using var core = new FakeCommand(new FakeAnswer { Output = """{"src/lib.rs":[]}""" });

        ReportCoverage report = (await new CallersContext().CheckAsync(() => RustCodeCoverage.MeasureAsync(
            new RustEngine(core.FilePath, cargo.FilePath),
            package,
            new MutationFilter { IncludeFiles = ["src/**"], ExcludeMutators = ["string.*"] },
            work,
            target,
            name => name == "RUSTFLAGS" ? flags : "other",
            TestContext.Current.CancellationToken))).ToReport();

        Assert.Multiple(
            () => report.Note.ShouldBe(RustCodeCoverage.NoBranches),
            () => report.Text().ShouldBe("lines 50.0% (1/2) · branches not measured · methods 100.0% (1/1)"));

        string[] tests = ["test", "--tests", "--manifest-path", Path.Combine(copy, RustLanguageModule.ProjectFileName)];
        IReadOnlyList<FakeCall> calls = cargo.Calls;
        Assert.Multiple(
            () => calls.Select(c => c.Arguments).ShouldBe([["--print", "target-libdir"], ["metadata", "--no-deps", "--format-version", "1", "--manifest-path", manifest], [.. tests, "--no-run", "--message-format=json"], [.. tests, "--no-fail-fast"]]),
            () => Assert.All(calls.Skip(1), c => (c.Variables["RUSTFLAGS"], c.Variables["CARGO_TARGET_DIR"], c.Variables["CARGO_PROFILE_DEV_DEBUG"], c.Variables["CARGO_PROFILE_TEST_DEBUG"]).ShouldBe((expectedFlags, target, "0", "0"))),
            // What build scripts and macros count goes elsewhere.
            () => calls.Skip(2).Select(c => c.Variables["LLVM_PROFILE_FILE"]).ShouldBe([Path.Combine(work, "build", "%m.profraw"), Path.Combine(work, "counts", "%p-%m.profraw")]));
        (await File.ReadAllLinesAsync(Path.Combine(work, "counts.txt"), TestContext.Current.CancellationToken)).ShouldBe([Path.Combine(work, "counts", "%p-%m.profraw")]);
        (await File.ReadAllLinesAsync(Path.Combine(work, "programs.txt"), TestContext.Current.CancellationToken)).ShouldBe(["\"--object\" \"/t/shop-1\""]);
        Assert.Multiple(
            () => llvm.Calls.Count(c => c.Arguments.Contains("export")).ShouldBe(2),
            () => core.Calls.ShouldHaveSingleItem().Arguments.ShouldBe(["files", "--root", package, "--mutate", "src/**"]));
    }

    [Theory]
    [InlineData("--no-run", "The build with coverage failed: broken")]
    [InlineData("metadata", "cargo metadata failed: broken")]
    public async Task A_cargo_that_fails_is_an_error(string step, string message)
    {
        string manifest = Path.Combine(_root, "shop", RustLanguageModule.ProjectFileName);
        Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
        using FakeCommand cargo = FakeCommand.Tools(Path.Combine(_root, "cargo"), ["rustc"],
            new FakeAnswer { WhenArgument = "target-libdir", Output = Path.Combine(_root, "toolchain", "lib") },
            new FakeAnswer { WhenArgument = step, ExitCode = 1, Error = " broken\n" },
            new FakeAnswer { Output = JsonSerializer.Serialize(new { workspace_root = Path.GetDirectoryName(manifest), packages = new[] { new { name = "shop", manifest_path = manifest, targets = Array.Empty<string>() } } }) });
        using FakeCommand llvm = FakeCommand.Tools(Path.Combine(_root, "toolchain", "bin"), ["llvm-cov"]);

        (await Should.ThrowAsync<InvalidOperationException>(() => RustCodeCoverage.MeasureAsync(
            new RustEngine("core", cargo.FilePath), manifest, MutationFilter.All, Path.Combine(_root, "work"), _root, TestContext.Current.CancellationToken))).Message.ShouldBe(message);
    }

    [Fact]
    public async Task Arguments_are_required()
    {
        (await Should.ThrowAsync<ArgumentNullException>(() => RustCodeCoverage.MeasureAsync(null!, "", MutationFilter.All, "", "", TestContext.Current.CancellationToken))).ParamName.ShouldBe("engine");
        (await Should.ThrowAsync<ArgumentNullException>(() => RustCodeCoverage.MeasureAsync(new RustEngine("", ""), "", null!, "", "", TestContext.Current.CancellationToken))).ParamName.ShouldBe("filter");
    }

    [Theory]
    [InlineData(7, 1)]
    [InlineData(8, 0)]
    [InlineData(12, 0)]
    [InlineData(13, 1)]
    public void Lines_from_the_first_to_the_last_of_a_test_module_are_no_code(int line, int counted)
    {
        var files = new Dictionary<string, int[][]> { ["a.rs"] = [[2, 3], [8, 12]] };

        ReportCoverage report = RustCodeCoverage.Read(new LlvmCoverage.Export($"SF:/ws/a.rs\nDA:1,1\nDA:{line},1\nend_of_record\n", Functions()), "/ws", files).ToReport();

        (report.Lines!.Total, report.Note, report.Branches).ShouldBe((1 + counted, RustCodeCoverage.NoBranches, null));
    }

    [Fact]
    public void Every_program_of_a_build_is_measured() => CargoOutput.Programs("""
            warning: noise }
            {"reason":"compiler-artifact","executable":"/t/a"}
              {"reason":"compiler-artifact","executable":null}
            {"reason":"build-finished"}
            {"executable":"/t/b"}

            """).ShouldBe(["/t/a", "/t/b"]);

    [Fact]
    public void Code_of_tests_is_left_out()
    {
        const string Lcov = "SF:/ws/a/src/lib.rs\nDA:1,1\nDA:9,1\nend_of_record\nSF:/ws/a/build.rs\nDA:1,1\nend_of_record\n";

        ReportCoverage report = RustCodeCoverage.Read(new LlvmCoverage.Export(Lcov, Functions(("/ws/a/src/lib.rs", 1), ("/ws/a/src/lib.rs", 9))), "/ws/a", new Dictionary<string, int[][]> { ["src/lib.rs"] = [[8, 12]] }).ToReport();

        Assert.Equal((1, 1), (report.Lines!.Total, report.Methods!.Total));
        Assert.Equal(["src/lib.rs"], report.Files!.Select(f => f.Path));
    }

    [Fact]
    public async Task Programs_that_count_nothing_have_no_figures()
    {
        string manifest = Path.Combine(_root, "shop", RustLanguageModule.ProjectFileName);
        Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
        using FakeCommand cargo = FakeCommand.Tools(Path.Combine(_root, "cargo"), ["rustc"],
            new FakeAnswer { WhenArgument = "target-libdir", Output = Path.Combine(_root, "toolchain", "lib") },
            new FakeAnswer { WhenArgument = "--no-run", Output = """{"reason":"compiler-artifact","executable":"/t/shop-1"}""" },
            new FakeAnswer { Output = JsonSerializer.Serialize(new { workspace_root = Path.GetDirectoryName(manifest), packages = new[] { new { name = "shop", manifest_path = manifest, targets = Array.Empty<string>() } } }) });
        using FakeCommand llvm = FakeCommand.Tools(Path.Combine(_root, "toolchain", "bin"), ["llvm-cov"]);

        (await RustCodeCoverage.MeasureAsync(
            new RustEngine("core", cargo.FilePath), manifest, MutationFilter.All, Path.Combine(_root, "work"), _root, TestContext.Current.CancellationToken)).ToReport().Note.ShouldBe("No test of the package ran.");
    }

    [Fact]
    public async Task Without_a_compiler_next_to_cargo_the_one_on_the_path_is_asked()
    {
        using var cargo = new FakeCommand(new FakeAnswer { Error = "not cargo", ExitCode = 1 });
        string outcome;
        try
        {
            outcome = (await RustCodeCoverage.MeasureAsync(
                new RustEngine("core", cargo.FilePath), HandEdits.Fixture("rust-calculator"), MutationFilter.All, _root, _root, TestContext.Current.CancellationToken)).ToReport().Note!;
        }
        catch (InvalidOperationException ex)
        {
            outcome = ex.Message;
        }

        // What comes of it depends on what the machine has.
        (outcome == RustCodeCoverage.NoTools || outcome == "cargo metadata failed: not cargo" || outcome.StartsWith("Could not start rustc: ", StringComparison.Ordinal)).ShouldBeTrue(outcome);
    }
}

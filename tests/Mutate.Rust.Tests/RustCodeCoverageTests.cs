using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Rust.Tests;

/// <summary>The code coverage of a Rust package, on tests/fixtures/rust-calculator with the real cargo, and with a fake one.</summary>
public sealed class RustCodeCoverageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-rust-coverage-").FullName;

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
            Assert.Equal("No test of the package ran.", (await measuring).ToReport().Note);
            Assert.True(File.Exists(Path.Combine(_root, "work", "src", RustLanguageModule.ProjectFileName)));
        }
        else
        {
            Assert.Equal(error, (await Assert.ThrowsAsync<InvalidOperationException>(() => measuring)).Message);
        }
    }

    [Fact]
    public void Code_of_tests_is_left_out()
    {
        const string Lcov = "SF:/ws/a/src/lib.rs\nFN:1,add\nFN:9,test\nFNDA:1,add\nFNDA:1,test\nDA:1,1\nDA:9,1\nend_of_record\nSF:/ws/a/build.rs\nDA:1,1\nend_of_record\n";

        ReportCoverage report = RustCodeCoverage.Read(new LlvmCoverage.Export(Lcov, null), "/ws/a", new Dictionary<string, int[][]> { ["src/lib.rs"] = [[8, 12]] }).ToReport();

        Assert.Equal((1, 1), (report.Lines!.Total, report.Methods!.Total));
        Assert.Equal(["src/lib.rs"], report.Files!.Select(f => f.Path));
    }
}

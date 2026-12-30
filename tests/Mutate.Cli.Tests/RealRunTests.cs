using System.Text.Json;
using MutateNet.Core;
using MutateNet.Cpp;
using MutateNet.Go;
using MutateNet.Java;
using MutateNet.JavaScript;
using MutateNet.Mtp;
using MutateNet.Php;
using MutateNet.Python;
using MutateNet.Rust;
using MutateNet.Tree;

namespace MutateNet.Cli.Tests;

/// <summary>
/// Whole runs with nothing faked: the real engine, compiler and test tool of each language on a small project. (C# and F#
/// runs are in <see cref="SolutionRunTests"/> and in the other languages' own projects.) Skipped where a tool is missing.
/// </summary>
public sealed class RealRunTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-real-").FullName;

    public void Dispose() => TestSandbox.TryDeleteDirectory(_root);

    [Theory]
    [InlineData("monitoring")]
    [InlineData("switch")]
    public async Task A_Python_project(string coverage)
    {
        SkipWithout(() => PythonEngine.Locate(_root));
        Copy("python-calculator");

        (int exit, string output, string error) = await RunAsync("pyproject.toml", "--python-coverage", coverage);
        if (error.Contains("pytest is not installed", StringComparison.Ordinal))
        {
            Assert.Skip(error);
        }

        Assert.Equal((0, ""), (exit, error));
        // Python before 3.12 has no sys.monitoring and always uses the switch. The line of code that monitoring sees run
        // may hold a mutant in a part that did not; the switch knows the difference.
        bool monitored = output.Contains("\nPython coverage: monitoring", StringComparison.Ordinal);
        Assert.False(monitored && coverage == "switch");
        Assert.Contains(
            monitored
                ? "\nMutants   76: Killed 69.7% (53) · Hit limit 2.6% (2) · Survived 15.8% (12) · No coverage 11.8% (9)\n"
                : "\nMutants   76: Killed 69.7% (53) · Hit limit 2.6% (2) · Survived 13.2% (10) · No coverage 14.5% (11)\n",
            output,
            StringComparison.Ordinal);
        Assert.Contains("  calculator/core.py:19  value < low -> value <= low  (rel.lt-to-le)\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_bytecode_of_a_Java_project()
    {
        SkipWithout(() => JavaEngine.Locate());
        Copy("java-bytecode");

        (int exit, string output, string error) = await RunAsync("pom.xml", "--bytecode", "generated", "--no-test");

        Assert.Multiple(
            () => (exit, error).ShouldBe((0, "")),
            () => output.ShouldMatch(@"\nBytecode mutation \(generated\): [1-9]\d* mutants in 3 files\n"));
    }

    [Fact]
    public async Task A_Go_module()
    {
        SkipWithout(() => GoEngine.Locate());
        Copy("go-calculator");

        (int exit, string output, string error) = await RunAsync("go.mod");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("\nMutants   26: Killed 76.9% (20) · Hit limit 3.8% (1) · Survived 15.4% (4) · No coverage 3.8% (1)\n", output, StringComparison.Ordinal);
        Assert.Contains("  calc.go:29  value < min -> value <= min  (rel.lt-to-le)\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Rust_package()
    {
        SkipWithout(() => RustEngine.Locate());
        Copy("rust-calculator");

        (int exit, string output, string error) = await RunAsync("Cargo.toml");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("\nMutants   67: Killed 73.1% (49) · Hit limit 3.0% (2) · Survived 6.0% (4) · No coverage 17.9% (12)\n", output, StringComparison.Ordinal);
        Assert.Contains("  src/lib.rs:20  value < min -> value <= min  (rel.lt-to-le)\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Java_project()
    {
        SkipWithout(() => JavaEngine.Locate());
        Tool("mvn");
        Copy("java-calculator");

        (int exit, string output, string error) = await RunAsync("pom.xml");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("\nMutants   37: Killed 64.9% (24) · Hit limit 10.8% (4) · Survived 10.8% (4) · No coverage 13.5% (5)\n", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("c-calculator", "\nMutants   26: Killed 65.4% (17) · Hit limit 3.8% (1) · Survived 15.4% (4) · No coverage 15.4% (4)\n")]
    [InlineData("cpp-calculator", "\nMutants   34: Killed 82.4% (28) · Hit limit 2.9% (1) · Survived 14.7% (5) · No coverage 0%\n")]
    public async Task A_CMake_project(string fixture, string mutants)
    {
        SkipWithout(() => CppEngine.Locate());
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Another compiler may leave out other mutants.");
        Copy(fixture);

        (int exit, string output, string error) = await RunAsync("CMakeLists.txt");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains(mutants, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_PHP_project()
    {
        SkipWithout(() => PhpEngine.Locate());
        string composer = Tool("composer");
        Copy("php-calculator");
        ProcessResult install = await ProcessRunner.RunAsync(composer, ["install", "--quiet", "--no-interaction"], _root, null, null, TestContext.Current.CancellationToken);
        Assert.SkipWhen(install.ExitCode != 0, $"composer install failed: {install.Error}");

        (int exit, string output, string error) = await RunAsync("composer.json");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("\nMutants   59: Killed 76.3% (45) · Hit limit 1.7% (1) · Survived 15.3% (9) · No coverage 6.8% (4)\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_JavaScript_project_tested_with_node()
    {
        SkipWithout(() => NodeEngine.Locate(null));
        Write("package.json", """{ "name": "less", "type": "module", "scripts": { "test": "node --test" } }""");
        Write("src/less.js", "export const less = (a, b) => a < b;\n");
        Write("test/less.test.js", """
            import test from "node:test";
            import assert from "node:assert";
            import { less } from "../src/less.js";

            test("one is less than two", () => {
                assert.equal(less(1, 2), true);
                assert.equal(less(2, 1), false);
            });
            """);

        (int exit, string output, string error) = await RunAsync("package.json");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("  src/less.js:1  a < b -> a <= b  (rel.lt-to-le)\n", output, StringComparison.Ordinal);
        using JsonDocument report = JsonDocument.Parse(File.ReadAllText(Path.Combine(_root, ".mutate", "mutate-report.json")));
        Assert.Equal(1, report.RootElement.GetProperty("score").GetProperty("survived").GetInt32());
    }

    [Fact]
    public async Task The_public_entry_point_needs_its_arguments()
    {
        using var writer = new StringWriter();

        await Assert.ThrowsAsync<ArgumentNullException>("args", () => CliApp.RunAsync(null!, "mutate", writer, writer, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>("output", () => CliApp.RunAsync(["--version"], "mutate", null!, writer, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>("error", () => CliApp.RunAsync(["--version"], "mutate", writer, null!, TestContext.Current.CancellationToken));
    }

    private static void SkipWithout(Action locate)
    {
        try
        {
            locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
        }
    }

    private static string Tool(string name)
    {
        string? path = ToolPath.Find(name, null, Environment.GetEnvironmentVariable);
        Assert.SkipWhen(path is null, $"{name} was not found.");
        return path!;
    }

    private async Task<(int Exit, string Output, string Error)> RunAsync(string project, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exit = await CliApp.RunAsync(
            ["run", "--project", Path.Combine(_root, project), "--output", Path.Combine(_root, ".mutate"), "--concurrency", "2", "--reporter", "json", .. args],
            "mutate", output, error, TestContext.Current.CancellationToken);
        return (exit, output.ToString().ReplaceLineEndings("\n").Replace('\\', '/'), error.ToString());
    }

    private void Write(string path, string text)
    {
        string full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private void Copy(string fixture)
    {
        string source = Path.Combine(RepositoryRoot(), "tests", "fixtures", fixture);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file);
            if (!relative.Split(Path.DirectorySeparatorChar).Any(p => p is "target" or ".mutate" or "__pycache__" or ".pytest_cache" or ".venv"))
            {
                Write(relative, File.ReadAllText(file));
            }
        }
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository was not found.");
    }
}

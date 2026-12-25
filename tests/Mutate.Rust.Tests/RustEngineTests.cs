using System.Runtime.InteropServices;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Rust.Tests;

public sealed class RustEngineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-rust-engine-").FullName;
    private readonly Dictionary<string, string?> _variables = [];

    private static string CoreName => OperatingSystem.IsWindows() ? "mutate-rust-core.exe" : "mutate-rust-core";

    private static string CargoName => OperatingSystem.IsWindows() ? "cargo.exe" : "cargo";

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Touch(params string[] parts)
    {
        string path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    private RustEngine Locate() => RustEngine.Locate(_variables.GetValueOrDefault, Path.Combine(_root, "tool", "bin"), Path.Combine(_root, "home"));

    [Fact]
    public void The_variable_names_the_engine_and_the_path_has_cargo()
    {
        string core = Touch("elsewhere", "core");
        string cargo = Touch("cargo path", CargoName);
        _variables["MUTATE_RUST_CORE"] = Path.Combine(_root, "cargo path", "..", "elsewhere", "core");
        _variables["PATH"] = string.Join(Path.PathSeparator, Path.Combine(_root, "empty"), $"\"{Path.Combine(_root, "cargo path")}\"");
        Touch("home", ".cargo", "bin", CargoName);

        Assert.Equal(new RustEngine(core, cargo), Locate());
    }

    [Fact]
    public void A_variable_that_names_no_file_is_an_error()
    {
        Touch("tool", "rust", "mutate-rust-core", "target", "release", CoreName);
        string missing = Path.Combine(_root, "missing");
        _variables["MUTATE_RUST_CORE"] = missing;

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(Locate);

        Assert.Equal($"MUTATE_RUST_CORE points to {missing}, which does not exist.", error.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Without_the_variable_the_shipped_engine_comes_before_one_built_in_the_repository(string? configured)
    {
        _variables["MUTATE_RUST_CORE"] = configured;
        _variables["CARGO"] = Touch("cargo");
        string built = Touch("rust", "mutate-rust-core", "target", "release", CoreName);
        Assert.Equal(built, Locate().CorePath);

        string shipped = Touch("tool", "bin", "rust", "native", RuntimeInformation.RuntimeIdentifier, CoreName);
        Assert.Equal(shipped, Locate().CorePath);
    }

    [Fact]
    public void A_missing_engine_says_how_to_get_it()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(Locate);

        Assert.Equal("The Rust engine (mutate-rust-core) was not found. Build rust/mutate-rust-core, or set MUTATE_RUST_CORE.", error.Message);
    }

    [Fact]
    public void Cargo_comes_from_its_variable_then_the_path_then_cargo_home_then_the_home_folder()
    {
        _variables["MUTATE_RUST_CORE"] = Touch("core");
        string atHome = Touch("home", ".cargo", "bin", CargoName);
        _variables["CARGO"] = Path.Combine(_root, "missing");
        _variables["CARGO_HOME"] = "";
        Assert.Equal(atHome, Locate().CargoPath);

        string inCargoHome = Touch("cargo home", "bin", CargoName);
        _variables["CARGO_HOME"] = Path.Combine(_root, "cargo home");
        Assert.Equal(inCargoHome, Locate().CargoPath);

        string onPath = Touch("path", CargoName);
        _variables["PATH"] = Path.Combine(_root, "path");
        Assert.Equal(onPath, Locate().CargoPath);

        string named = Touch("named", "my-cargo");
        _variables["CARGO"] = named;
        Assert.Equal(named, Locate().CargoPath);
    }

    [Fact]
    public void Missing_cargo_says_how_to_get_it()
    {
        _variables["MUTATE_RUST_CORE"] = Touch("core");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(Locate);

        Assert.Equal("cargo was not found. Install Rust from https://rustup.rs, or set CARGO to cargo's path.", error.Message);
    }

    [Fact]
    public void Filters_become_engine_arguments()
    {
        var filter = new MutationFilter { IncludeFiles = ["a.rs", "b/*.rs"], ExcludeFiles = ["c.rs"], ExcludeMutators = ["string.*", "bool.negate"] };

        Assert.Equal(
            ["--mutate", "a.rs", "--mutate", "b/*.rs", "--mutate", "!c.rs", "--exclude-mutator", "string.*", "--exclude-mutator", "bool.negate"],
            RustEngine.FilterArguments(filter));
    }

    [Fact]
    public async Task The_engine_gets_the_arguments_and_its_output_is_returned()
    {
        using var core = new FakeCommand(new FakeAnswer { Output = "answer\n", Error = "a warning" });

        Assert.Equal("answer\n", await new RustEngine(core.FilePath, "cargo").RunCoreAsync(["one", "two words"], TestContext.Current.CancellationToken));

        Assert.Equal(["one", "two words"], Assert.Single(core.Calls).Arguments);
    }

    [Fact]
    public async Task A_failed_engine_reports_its_error_output()
    {
        using var core = new FakeCommand(new FakeAnswer { Output = "half", Error = "\n  no such crate \n", ExitCode = 2 });

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new RustEngine(core.FilePath, "cargo").RunCoreAsync(["x"], TestContext.Current.CancellationToken));

        Assert.Equal("mutate-rust-core failed: no such crate", error.Message);
    }

    [Fact]
    public async Task The_engine_does_not_come_back_to_the_callers_context()
    {
        using var core = new FakeCommand(new FakeAnswer { Output = "answer" });

        Assert.Equal("answer", await new CallersContext().CheckAsync(() => new RustEngine(core.FilePath, "cargo").RunCoreAsync(["one"], TestContext.Current.CancellationToken)));
    }
}

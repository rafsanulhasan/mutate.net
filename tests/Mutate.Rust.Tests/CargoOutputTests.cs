using System.Text.Json;

namespace MutateNet.Rust.Tests;

/// <summary>What cargo and rustc write as JSON lines.</summary>
public sealed class CargoOutputTests
{
    private static readonly string s_manifest = Path.Combine(Path.GetTempPath(), "shop", "Cargo.toml");

    private static string Artifact(string name, string kind, object? executable, bool test = true, string? manifest = null) => JsonSerializer.Serialize(new
    {
        reason = "compiler-artifact",
        manifest_path = manifest ?? s_manifest,
        target = new { name, kind = new[] { kind, "other" } },
        profile = new { test },
        executable,
    });

    private static string Message(string level, object? rendered, string message, params object[] spans) =>
        JsonSerializer.Serialize(new { reason = "compiler-message", message = new { level, rendered, message, spans } });

    [Fact]
    public void Finds_the_packages_test_binaries_with_the_library_first_then_by_kind_and_name()
    {
        string output = string.Join('\n',
            "   Compiling shop v0.1.0",
            Artifact("zeta", "test", "/t/zeta"),
            Artifact("alpha", "test", "/t/alpha"),
            Artifact("shop", "bin", "/t/bin"),
            "",
            "  " + Artifact("shop", "lib", "/t/lib") + "\r",
            Artifact("Beta", "test", "/t/beta"),
            Artifact("not-a-test", "bin", "/t/plain", test: false),
            Artifact("no-program", "lib", null),
            Artifact("dependency", "lib", "/t/dependency", manifest: Path.Combine(Path.GetTempPath(), "other", "Cargo.toml")),
            """{"reason":"compiler-artifact"}""",
            """{"reason":"build-script-executed"}""",
            """{"other":1}""",
            """{"reason":"build-finished","success":true}""");

        (List<TestBinary> binaries, List<CompilerError> errors) = CargoOutput.ParseBuild(output, s_manifest);

        Assert.Empty(errors);
        Assert.Equal(
            [new("shop", "lib", "/t/lib"), new("shop", "bin", "/t/bin"), new("Beta", "test", "/t/beta"), new("alpha", "test", "/t/alpha"), new TestBinary("zeta", "test", "/t/zeta")],
            binaries);
        Assert.Equal(["lib", "bin shop", "test Beta", "test alpha", "test zeta"], binaries.Select(b => b.DisplayName));
    }

    [Fact]
    public void Reads_errors_with_the_places_they_are_about()
    {
        string output = string.Join('\n',
            Message(
                "error",
                "error[E0369]: no\n --> src/lib.rs\n\n",
                "no",
                new { is_primary = true, file_name = "src/lib.rs", byte_start = 4, byte_end = 9 },
                new { is_primary = false, file_name = "src/lib.rs", byte_start = 1, byte_end = 2 },
                new { is_primary = true, file_name = "src/a.rs", byte_start = 7, byte_end = 8 }),
            Message("warning", "a warning", "a warning"),
            Message("error: internal compiler error", null, " it broke "),
            """{"reason":"compiler-message","message":{"level":"error","message":"plain","spans":[]}}""",
            """{"reason":"compiler-message","message":{"level":"error","message":null,"spans":[]}}""");

        (List<TestBinary> binaries, List<CompilerError> errors) = CargoOutput.ParseBuild(output, s_manifest);

        Assert.Empty(binaries);
        Assert.Equal(["error[E0369]: no\n --> src/lib.rs", "it broke", "plain", ""], errors.Select(e => e.Message));
        Assert.Equal([("src/lib.rs", 4, 9), ("src/a.rs", 7, 8)], errors[0].Spans);
        Assert.All(errors.Skip(1), e => Assert.Empty(e.Spans));
    }

    private static string Metadata(params string[] kinds) => JsonSerializer.Serialize(new
    {
        workspace_root = "/ws",
        packages = new object[]
        {
            new { name = "other", manifest_path = Path.Combine(Path.GetTempPath(), "other", "Cargo.toml"), targets = Array.Empty<object>() },
            new { name = "shop", manifest_path = s_manifest, targets = kinds.Select(k => new { kind = k.Split('+'), src_path = $"/ws/{k}.rs" }) },
        },
    });

    [Fact]
    public void The_crate_roots_are_the_targets_with_product_code()
    {
        (string name, string workspace, List<string> roots) = CargoOutput.ParseMetadata(
            Metadata("lib", "rlib", "bin", "cdylib", "staticlib", "dylib", "test", "example", "bench", "custom-build", "x+lib"), s_manifest);

        Assert.Equal(("shop", "/ws"), (name, workspace));
        Assert.Equal(["/ws/lib.rs", "/ws/rlib.rs", "/ws/bin.rs", "/ws/cdylib.rs", "/ws/staticlib.rs", "/ws/dylib.rs", "/ws/x+lib.rs"], roots);
    }

    [Fact]
    public void A_workspace_without_the_package_is_an_error()
    {
        string workspace = Path.Combine(Path.GetTempPath(), "ws", "Cargo.toml");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => CargoOutput.ParseMetadata(Metadata("lib"), workspace));

        Assert.Equal($"{workspace} has no [package]. Point --project at a package's Cargo.toml, not a virtual workspace.", error.Message);
    }

    [Fact]
    public void The_same_path_can_be_written_differently()
    {
        string path = Path.Combine(Path.GetTempPath(), "shop");

        Assert.True(CargoOutput.SamePath(path, Path.Combine(path, "src", "..") + Path.DirectorySeparatorChar));
        Assert.True(CargoOutput.SamePath(path + Path.DirectorySeparatorChar, path));
        Assert.False(CargoOutput.SamePath(path, path + "s"));
        Assert.Equal(OperatingSystem.IsWindows(), CargoOutput.SamePath(path, path.ToUpperInvariant()));
        Assert.False(CargoOutput.SamePath(null, path));
        Assert.False(CargoOutput.SamePath(path, null));
        Assert.False(CargoOutput.SamePath(null, null));
    }
}

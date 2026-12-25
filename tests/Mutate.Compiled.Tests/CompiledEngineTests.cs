using System.Runtime.InteropServices;
using System.Text;
using MutateNet.Testing;

namespace MutateNet.Compiled.Tests;

public sealed class CompiledEngineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-wasm-engine-").FullName;
    private string? _configured;

    private static string CoreName => OperatingSystem.IsWindows() ? "mutate-wasm-core.exe" : "mutate-wasm-core";

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Touch(params string[] parts)
    {
        string path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    private CompiledEngine Locate() => CompiledEngine.Locate(CompiledKind.Wasm, name => name == "MUTATE_WASM_CORE" ? _configured : null, Path.Combine(_root, "tool", "bin"));

    [Fact]
    public void The_variable_names_the_engine()
    {
        string core = Touch("elsewhere", "core");
        Touch("rust", "mutate-wasm-core", "target", "release", CoreName);
        _configured = Path.Combine(_root, "elsewhere", "..", "elsewhere", "core");

        Assert.Equal(new CompiledEngine(CompiledKind.Wasm, core), Locate());
    }

    [Fact]
    public void A_variable_that_names_no_file_is_an_error()
    {
        Touch("rust", "mutate-wasm-core", "target", "release", CoreName);
        _configured = Path.Combine(_root, "missing");

        Assert.Equal($"MUTATE_WASM_CORE points to {_configured}, which does not exist.", Assert.Throws<InvalidOperationException>(Locate).Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Without_the_variable_the_shipped_engine_comes_before_one_built_in_the_repository(string? configured)
    {
        _configured = configured;
        string built = Touch("rust", "mutate-wasm-core", "target", "release", CoreName);
        Assert.Equal(built, Locate().CorePath);

        string shipped = Touch("tool", "bin", "wasm", "native", RuntimeInformation.RuntimeIdentifier, CoreName);
        Assert.Equal(shipped, Locate().CorePath);
    }

    [Fact]
    public void A_missing_engine_says_how_to_get_it() => Assert.Equal(
        "The WebAssembly engine (mutate-wasm-core) was not found. Build rust/mutate-wasm-core, or set MUTATE_WASM_CORE.",
        Assert.Throws<InvalidOperationException>(Locate).Message);

    [Fact]
    public async Task A_failed_engine_reports_its_error_output()
    {
        using var core = new FakeCommand(new FakeAnswer { Output = "half", Error = "\n  bad magic \n", ExitCode = 2 });

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new CompiledEngine(CompiledKind.Wasm, core.FilePath).RunCoreAsync(["x"], TestContext.Current.CancellationToken));

        Assert.Equal("mutate-wasm-core failed: bad magic", error.Message);
    }

    [Fact]
    public void A_path_without_wildcards_is_the_file_itself_when_it_exists()
    {
        string module = Touch("a.wasm");

        Assert.Equal([module], CompiledFiles.Find(CompiledKind.Wasm, module));
        Assert.Empty(CompiledFiles.Find(CompiledKind.Wasm, Path.Combine(_root, "b.wasm")));
    }

    [Fact]
    public void A_glob_takes_the_newest_build_of_each_module()
    {
        string old = Touch("target", "debug", "build", "x", "unit-0123456789abcdef.wasm");
        string current = Touch("target", "debug", "build", "y", "unit-fedcba9876543210.wasm");
        string other = Touch("target", "debug", "shop-api.wasm");
        Touch("target", "debug", "unit-0123456789abcdef.d");
        Touch("other", "unit-0000000000000000.wasm");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-1));
        File.SetLastWriteTimeUtc(current, DateTime.UtcNow);

        Assert.Equal([current, other], CompiledFiles.Find(CompiledKind.Wasm, Path.Combine(_root, "target", "**", "*.wasm")).OrderBy(Path.GetFileName, StringComparer.Ordinal).Reverse());
        Assert.Equal([current], CompiledFiles.Find(CompiledKind.Wasm, Path.Combine(_root, "t?rget", "**", "unit-*")));
        Assert.Empty(CompiledFiles.Find(CompiledKind.Wasm, Path.Combine(_root, "target", "*.wasm")));
        Assert.Empty(CompiledFiles.Find(CompiledKind.Wasm, Path.Combine(_root, "missing", "*.wasm")));
    }

    [Fact]
    public void Each_kind_has_its_own_engine_and_variable()
    {
        Assert.Equal(("--native", "mutate-native-core", "MUTATE_NATIVE_CORE"), (CompiledKind.Native.Option, CompiledKind.Native.EngineName, CompiledKind.Native.EngineVariable));
        Assert.Equal(
            "The machine code engine (mutate-native-core) was not found. Build rust/mutate-native-core, or set MUTATE_NATIVE_CORE.",
            Assert.Throws<InvalidOperationException>(() => CompiledEngine.Locate(CompiledKind.Native, _ => null, _root)).Message);
    }

    [Fact]
    public void A_glob_takes_programs_only()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Files have no execute permission here.");
        string Program(string name, string content = "\u007fELF..", bool executable = true)
        {
            string path = Touch("target", "debug", name);
            File.WriteAllText(path, content);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, executable ? UnixFileMode.UserRead | UnixFileMode.UserExecute : UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            return path;
        }

        string old = Program("shop-0123456789abcdef");
        string current = Program("shop-fedcba9876543210");
        string dotted = Program("shop.test");
        Program("shop.so");
        Program("shop.o");
        Program("shop-api.rlib", executable: false);
        Program("shop.sh", "#!/bin/sh\n");
        Program("shop.txt", "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-1));

        Assert.Equal([current, dotted], CompiledFiles.Find(CompiledKind.Native, Path.Combine(_root, "target", "**", "shop*")).Order(StringComparer.Ordinal));
        Assert.Equal("shop", CompiledFiles.DisplayName(current));
        Assert.Equal("shop.test", CompiledFiles.DisplayName(dotted));
        Assert.Equal("shop", CompiledFiles.DisplayName(current + ".exe"));
    }

    [Theory]
    [InlineData("shop.exe", "MZ..", "WINDOWS", true)]
    [InlineData("shop.EXE", "MZ..", "WINDOWS", true)]
    [InlineData("shop.exe", "x", "WINDOWS", false)]
    [InlineData("shop.dll", "MZ..", "WINDOWS", false)]
    [InlineData("shop.pdb", "Microsoft C/C++ MSF 7.00", "WINDOWS", false)]
    [InlineData("shop", "\u007fELF..", "WINDOWS", false)]
    [InlineData("shop.exe", "MZ..", "LINUX", false)]
    [InlineData("shop", "\u007fELF..", "LINUX", true)]
    [InlineData(".shop.mutate-1-2", "\u007fELF..", "LINUX", false)]
    [InlineData("shop", "\u00cf\u00fa\u00ed\u00fe..", "OSX", true)]
    [InlineData("shop.dylib", "\u00cf\u00fa\u00ed\u00fe..", "OSX", false)]
    [InlineData("shop", "\u007fELF..", "OSX", false)]
    public void A_program_is_told_by_its_name_and_first_bytes(string name, string content, string system, bool expected)
    {
        string path = Touch("target", name);
        File.WriteAllText(path, content, Encoding.Latin1);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.Equal(expected, CompiledKind.IsNativeProgram(path, OSPlatform.Create(system)));
    }

    [Fact]
    public void Each_kind_has_its_names()
    {
        CompiledKind.All.Select(k => (k.Component, k.Title, k.File)).ShouldBe([("wasm", "WebAssembly", "WebAssembly module"), ("native", "machine code", "Program"), ("llvm", "LLVM IR", "Program")]);
    }

    [Fact]
    public void A_glob_sorts_by_name_and_takes_the_first_of_builds_of_the_same_moment()
    {
        string second = Touch("x", "b-fedcba9876543210.wasm");
        string first = Touch("x", "b-0123456789abcdef.wasm");
        string[] others = [Touch("x", "a.wasm"), Touch("x", "c.wasm")];
        DateTime now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(first, now);
        File.SetLastWriteTimeUtc(second, now);

        Assert.Multiple(
            () => CompiledFiles.Find(CompiledKind.Wasm, Path.Combine(_root, "x", "*.wasm")).ShouldBe([others[0], first, others[1]]),
            () => CompiledFiles.Find(CompiledKind.Wasm, Path.Combine(_root, "x")).ShouldBeEmpty());
    }

    [Fact]
    public void A_path_without_wildcards_is_taken_whatever_its_name()
    {
        string file = Touch("module.bin");

        CompiledFiles.Find(CompiledKind.Wasm, file).ShouldBe([file]);
    }
}

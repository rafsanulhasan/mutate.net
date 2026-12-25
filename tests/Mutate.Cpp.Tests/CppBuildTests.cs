using System.Text.Json;
using MutateNet.Asm;
using MutateNet.Core;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Cpp.Tests;

/// <summary><see cref="CppLanguageModule"/> with a fake engine, CMake and CTest.</summary>
public sealed class CppBuildTests : IDisposable
{
    private const string Listed = """{"tests":[{"name":"t","command":["/b/t"]}]}""";
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-cpp-build-").FullName;
    private readonly FakeCommand _core = new(new FakeAnswer { Output = Json() });
    private readonly FakeCommand _cmake = new();
    private readonly Dictionary<string, string?> _variables = new(StringComparer.Ordinal);

    private string Project => Path.Combine(_root, "shop");

    private string Manifest => Path.Combine(Project, "CMakeLists.txt");

    private string Work => Path.Combine(_root, "out", "cpp");

    private string Sandbox => Path.Combine(Work, "src");

    private string Build => Path.Combine(Work, "build");

    private string Cache => Path.Combine(Build, "CMakeCache.txt");

    public CppBuildTests()
    {
        Directory.CreateDirectory(Project);
        Directory.CreateDirectory(Path.Combine(Build, "CMakeFiles", "3.31"));
        File.WriteAllText(Manifest, "project(x)\n");
        File.WriteAllText(Path.Combine(Project, "a.c"), "int f() {\nreturn 1 + 2;\n}\n");
        File.WriteAllText(Path.Combine(Project, "test.c"), "int main() {}\n");
        // CTest is next to CMake.
        File.Copy(_cmake.FilePath, new CppEngine(new TreeEngine(""), _cmake.FilePath).CTestPath);
        CMake();
    }

    public void Dispose()
    {
        _core.Dispose();
        _cmake.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private FakeAnswer Configures(string name = "the-shop") => new() { WhenArgument = "-S", FilePath = Cache, FileText = $"X:STATIC=1\nCMAKE_PROJECT_NAME:STATIC={name}\n" };

    private static FakeAnswer Lists(string json = Listed) => new() { WhenArgument = "--show-only=json-v1", Output = json };

    private void CMake(params FakeAnswer[] first)
    {
        Directory.CreateDirectory(Path.Combine(Build, "CMakeFiles"));
        _cmake.Answer([.. first, Configures(), Lists(), new FakeAnswer { WhenArgument = "--build" }]);
    }

    private static string Json(string[]? errors = null, int[]? placed = null) => JsonSerializer.Serialize(new
    {
        mutants = new[] { 1, 2 }.Select(id => new
        {
            id,
            key = new string('a', 31) + id,
            mutatorId = "arith.plus-to-minus",
            description = "+ to -",
            filePath = "a.c",
            location = new { startLine = 2, startColumn = 8, endLine = 2, endColumn = 13, spanStart = 17, spanLength = 5 },
            originalText = "1 + 2",
            replacementText = "1 - 2",
            @static = false,
        }),
        errors = errors ?? [],
        warnings = new[] { "passed over" },
        placed = new Dictionary<string, int[][]> { ["a.c"] = [.. (placed ?? [1, 2]).Select(id => new[] { id, 12 * id, (12 * id) + 3, 12 * id, (12 * id) + 3, 0, 40 })] },
    });

    private CppLanguageModule Create(Dictionary<string, string>? variables = null) =>
        new(new CppEngine(new TreeEngine(_core.FilePath), _cmake.FilePath) { Variable = _variables.GetValueOrDefault }) { Variables = variables ?? [] };

    private Task<MutationBuildResult> BuildAsync(CppLanguageModule? module = null, string? project = null, MutationFilter? filter = null) =>
        (module ?? Create()).BuildAsync(new MutationBuildRequest(project ?? Manifest, Path.Combine(_root, "out"), filter ?? MutationFilter.All), TestContext.Current.CancellationToken);

    private FakeCall[] Configured => [.. _cmake.Calls.Where(c => c.Arguments.Contains("-S"))];

    [Theory]
    [InlineData("CMakeLists.txt")]
    [InlineData("")]
    public async Task Mutants_go_into_a_copy_that_CMake_builds(string project)
    {
        foreach (string folder in (string[])["build-debug", "kept"])
        {
            Directory.CreateDirectory(Path.Combine(Project, folder));
        }

        File.WriteAllText(Path.Combine(Project, "build-debug", "CMakeCache.txt"), "");
        Directory.CreateDirectory(Path.Combine(Sandbox, "old"));
        CppLanguageModule module = Create();
        Assert.Equal(("cpp", null), (module.Language, module.Tests));

        MutationBuildResult result = await new CallersContext().CheckAsync(() => BuildAsync(module, Path.Combine(Project, project), new MutationFilter { ExcludeFiles = ["x.c"] }));

        Assert.Empty(result.Errors);
        Assert.Equal(("the-shop", Manifest, "c", Build), (result.ProjectName, result.ProjectPath, result.Language, result.ArtifactPath));
        Assert.Equal([1, 2], result.Mutants.Select(m => m.Id));
        Assert.Equal(["passed over"], result.Warnings);
        Assert.Equal(["copy", "configure", "analyze", "compile"], result.Timings.Phases.Select(p => p.Key));
        Assert.Equal(["kept"], Directory.GetDirectories(Sandbox).Select(d => Path.GetFileName(d)));
        Assert.Equal("c", module.Language);
        Assert.Equal(2, module.Tests!.MutantCount);
        Assert.Equal(("t", Build), (Assert.Single(module.Tests.Tests).Name, module.Tests.Tests[0].Directory));
        Assert.Equal(["instrument", "--language", "c", "--root", Project, "--out", Sandbox, "--mutate", "!x.c", "--skip", ""], Assert.Single(_core.Calls).Arguments);
        Assert.Equal(["a.c"], File.ReadAllLines(Path.Combine(Work, "instrumented.txt")));
        Assert.Equal(["mutate_net.cmake", "mutate_net_switch.inc"], Directory.GetFiles(Path.Combine(Work, "cmake")).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));

        IReadOnlyList<FakeCall> calls = _cmake.Calls;
        Assert.Equal(["-S", Sandbox, "-B", Build, "-DCMAKE_BUILD_TYPE=Debug", $"-DCMAKE_PROJECT_INCLUDE={Path.Combine(Work, "cmake", "mutate_net.cmake").Replace('\\', '/')}"], calls[0].Arguments);
        Assert.Equal("src", Path.GetFileName(calls[0].Directory));
        Assert.Equal(["--build", Build, "--config", "Debug", "--parallel", $"{Environment.ProcessorCount}"], calls[1].Arguments);
        Assert.Equal(("C", "1033", "build"), (calls[1].Variables["LC_ALL"], calls[1].Variables["VSLANG"], Path.GetFileName(calls[1].Directory)));
        Assert.Equal(["--show-only=json-v1", "-C", "Debug"], calls[2].Arguments);
        Assert.Equal(3, calls.Count);
    }

    [Fact]
    public async Task The_fingerprint_is_that_of_the_code_without_mutants()
    {
        CppLanguageModule module = Create();
        await BuildAsync(module);
        string first = module.Tests!.Fingerprint;
        Assert.Equal(ResultCache.HashText("CMakeLists.txt\0project(x)\n\0test.c\0int main() {}\n\0"), first);

        File.WriteAllText(Path.Combine(Project, "a.c"), "int g() { return 5; }\nint h() {}\n\n\n");
        File.WriteAllText(Path.Combine(Project, "test.c"), "int main() {}\r\n");
        await BuildAsync(module);
        Assert.Equal(first, module.Tests!.Fingerprint);

        File.WriteAllText(Path.Combine(Project, "test.c"), "int main() { f(); }\n");
        await BuildAsync(module);
        Assert.NotEqual(first, module.Tests!.Fingerprint);
    }

    [Theory]
    [InlineData("a.h", "c")]
    [InlineData("a.S", "c")]
    [InlineData("a.hpp", "cpp")]
    [InlineData("a.CC", "cpp")]
    [InlineData("a.py", "c")]
    public async Task One_file_of_C_plus_plus_makes_it_a_C_plus_plus_project(string file, string language)
    {
        File.WriteAllText(Path.Combine(Project, file), "\n");

        Assert.Equal(language, (await BuildAsync()).Language);
    }

    [Theory]
    [InlineData("build.ninja", "-- -k 0")]
    [InlineData("Makefile", "-- -k")]
    public async Task A_build_goes_on_after_an_error(string file, string arguments)
    {
        File.WriteAllText(Path.Combine(Build, file), "");

        await BuildAsync();

        Assert.EndsWith(arguments, string.Join(' ', _cmake.Calls[1].Arguments), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_mutant_that_does_not_compile_is_left_out()
    {
        _core.Answer(new FakeAnswer { Output = Json(), Times = 1 }, new FakeAnswer { Output = Json(placed: [2]) });
        CMake(new FakeAnswer { WhenArgument = "--build", Times = 1, ExitCode = 1, Error = $"{Path.Combine(Sandbox, "a.c")}:2:4: error: bad\n" });

        MutationBuildResult result = await BuildAsync();

        Assert.Empty(result.Errors);
        Assert.Equal([(MutantStatus.CompileError, "bad"), (MutantStatus.Pending, null)], result.Mutants.Select(m => (m.Status, m.StatusReason)));
    }

    [Fact]
    public async Task A_build_that_fails_elsewhere_fails()
    {
        CMake(new FakeAnswer { WhenArgument = "--build", ExitCode = 1, Output = "no ", Error = "linker" });

        Assert.Equal(["The mutated project does not compile, and the errors are not in a mutant:", "no linker"], (await BuildAsync()).Errors);
    }

    [Fact]
    public async Task What_CMake_CTest_and_the_engine_say_is_shown()
    {
        CMake(new FakeAnswer { WhenArgument = "-S", ExitCode = 1, Output = "CMake ", Error = "Error" });
        MutationBuildResult result = await BuildAsync();
        Assert.Equal([$"CMake could not configure the project:{Environment.NewLine}CMake Error"], result.Errors);
        Assert.Equal(("shop", Manifest), (result.ProjectName, result.ProjectPath));
        Assert.Single(Configured);

        CMake(new FakeAnswer { WhenArgument = "--show-only=json-v1", ExitCode = 1, Output = "out", Error = "err " });
        Assert.Equal(["CTest could not list the tests: err out"], (await BuildAsync()).Errors);

        CMake(Lists("""{"tests":[]}"""));
        Assert.StartsWith("CTest finds no tests in this project. It needs enable_testing()", Assert.Single((await BuildAsync()).Errors), StringComparison.Ordinal);

        _core.Answer(new FakeAnswer { Output = Json(errors: ["cannot read a.c"]) });
        Assert.Equal(["cannot read a.c"], (await BuildAsync()).Errors);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task A_project_without_a_name_has_its_folders(string? name)
    {
        CMake(name is null ? new FakeAnswer { WhenArgument = "-S", FilePath = Cache, FileText = "Y=CMAKE_PROJECT_NAME:STATIC=no\n" } : Configures(name));

        Assert.Equal("shop", (await BuildAsync()).ProjectName);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("Unix Makefiles", false)]
    public async Task Ninja_builds_when_it_is_there_and_nothing_else_is_asked_for(string? generator, bool used)
    {
        File.WriteAllText(Path.Combine(_root, Platform.Executable("ninja", OperatingSystem.IsWindows())), "");
        _variables["PATH"] = _root;
        _variables["CMAKE_GENERATOR"] = generator;

        await BuildAsync(Create(new() { ["TESTS"] = "ON" }));

        string arguments = string.Join(' ', Configured[0].Arguments);
        Assert.Equal(used, arguments.Contains(" -G Ninja ", StringComparison.Ordinal));
        Assert.EndsWith(" -DTESTS=ON", arguments, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_build_folder_is_kept_while_the_variables_stay_the_same()
    {
        string kept = Path.Combine(Build, "kept.o");
        Dictionary<string, string> variables = new() { ["B"] = "2", ["A"] = "1" };
        await BuildAsync(Create(variables));
        Assert.Equal("A=1\nB=2\n", File.ReadAllText(Path.Combine(Build, "mutate-net-variables.txt")));
        File.WriteAllText(kept, "");

        await BuildAsync(Create(variables));
        Assert.True(File.Exists(kept));

        CMake(new FakeAnswer { WhenArgument = "-S", FilePath = Path.Combine(Build, "CMakeFiles", "x"), ExitCode = 1 });
        Assert.NotEmpty((await BuildAsync(Create())).Errors);
        Assert.False(File.Exists(kept));
    }

    [Fact]
    public async Task A_folder_that_mutate_net_did_not_configure_counts_as_without_variables()
    {
        string kept = Path.Combine(Build, "kept.o");
        File.WriteAllText(kept, "");
        File.WriteAllText(Cache, "");

        await BuildAsync();

        Assert.True(File.Exists(kept));
    }

    [Fact]
    public async Task A_folder_for_another_compiler_is_made_again()
    {
        File.WriteAllText(Cache, "");
        File.WriteAllText(Path.Combine(Build, "kept.o"), "");
        CMake(new FakeAnswer { WhenArgument = "-S", ExitCode = 1, Times = 1 }, new FakeAnswer { WhenArgument = "-S", ExitCode = 1, Error = "again", FilePath = Path.Combine(Build, "x"), });

        Assert.EndsWith("again", Assert.Single((await BuildAsync()).Errors), StringComparison.Ordinal);

        Assert.Equal(2, Configured.Length);
        Assert.False(File.Exists(Path.Combine(Build, "kept.o")));
    }

    [Fact]
    public async Task Files_that_lost_their_mutants_are_compiled_again()
    {
        DateTime old = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (string file in (string[])["a.c", "test.c"])
        {
            File.SetLastWriteTimeUtc(Path.Combine(Project, file), old);
        }

        File.WriteAllLines(Path.Combine(Work, "instrumented.txt"), ["a.c", "test.c", "gone.c"]);

        await BuildAsync();

        Assert.Equal(old, File.GetLastWriteTimeUtc(Path.Combine(Sandbox, "a.c")));
        Assert.InRange(File.GetLastWriteTimeUtc(Path.Combine(Sandbox, "test.c")), DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(1));
    }

    [Theory]
    [InlineData("x86_64")]
    [InlineData("aarch64")]
    public async Task Assembly_is_mutated_for_the_processor_that_CMake_builds_for(string processor)
    {
        File.WriteAllText(Path.Combine(Build, "CMakeFiles", "3.31", "CMakeSystem.cmake"), $"set(OTHER \"x\")\nset(CMAKE_SYSTEM_PROCESSOR \"{processor}\")\n");
        string text = processor == "aarch64" ? ".text\n.globl f\nf:\n    add x0, x0, x1\n    ret\n" : ".text\n.globl f\nf:\n    addq %rdi, %rax\n    ret\n";
        File.WriteAllText(Path.Combine(Project, "f.s"), text);
        AssemblyInstrumentation what = new(Project, Path.Combine(_root, "expected"), MutationFilter.All, processor, OperatingSystem.IsWindows() ? ObjectFormat.Coff : OperatingSystem.IsMacOS() ? ObjectFormat.MachO : ObjectFormat.Elf);
        Directory.CreateDirectory(what.OutputDirectory);
        File.Copy(Path.Combine(Project, "f.s"), Path.Combine(what.OutputDirectory, "f.s"));
        TreeOutput expected = AssemblyInstrumenter.Instrument(what, 3, new HashSet<int>());
        Assert.NotEmpty(expected.Mutants);

        MutationBuildResult result = await BuildAsync();

        // Nothing was really built, so no object has them; they are named.
        Assert.Equal(["passed over", .. expected.Warnings, "Not mutated, because the build does not use it: f.s"], result.Warnings);
        Assert.Equal([1, 2], result.Mutants.Select(m => m.Id));
        Assert.Equal(File.ReadAllText(Path.Combine(what.OutputDirectory, "f.s")), File.ReadAllText(Path.Combine(Sandbox, "f.s")));
        Assert.Equal(["a.c", "f.s"], File.ReadAllLines(Path.Combine(Work, "instrumented.txt")));
    }

    [Fact]
    public async Task A_project_with_mutants_in_its_assembly_only_is_an_assembly_project()
    {
        File.WriteAllText(Path.Combine(Build, "CMakeFiles", "3.31", "CMakeSystem.cmake"), "set(CMAKE_SYSTEM_PROCESSOR \"x86_64\")\n");
        File.WriteAllText(Path.Combine(Project, "f.s"), ".text\n.globl f\nf:\n    addq %rdi, %rax\n    ret\n");
        _core.Answer(new FakeAnswer { Output = """{"mutants":[],"errors":[],"warnings":[],"placed":{}}""" });
        // The object of a file names the mutants in it.
        _cmake.Answer(Configures(), Lists(), new FakeAnswer { WhenArgument = "--build", FilePath = Path.Combine(Build, "f.o"), FileText = "ELF mutate.net:asm:1; end" });
        CppLanguageModule module = Create();

        MutationBuildResult result = await BuildAsync(module);

        Assert.Empty(result.Errors);
        Assert.Contains(result.Mutants, m => m.Id == 1);
        Assert.All(result.Mutants, m => Assert.Equal("f.s", m.FilePath));
        Assert.Equal(("assembly", "assembly"), (result.Language, module.Language));
    }

    [Fact]
    public void Projects_and_mutators()
    {
        Assert.True(CppLanguageModule.IsProject(Path.Combine("x", "cmakelists.TXT")));
        Assert.False(CppLanguageModule.IsProject("Makefile"));
        _core.Answer(new FakeAnswer { Output = "arith.plus-to-minus\t+ to -\n" });
        CppLanguageModule module = Create();
        Assert.Equal(["arith.plus-to-minus", .. AssemblyMutators.All.Select(m => m.Id)], module.Mutators.Select(m => m.Id));
        Assert.Same(module.Mutators, module.Mutators);
        Assert.Equal("cpp", Assert.Single(_core.Calls).Arguments[^1]);
    }

    [Fact]
    public Task A_request_is_required() =>
        Assert.ThrowsAsync<ArgumentNullException>("request", () => Create().BuildAsync(null!, TestContext.Current.CancellationToken));
}

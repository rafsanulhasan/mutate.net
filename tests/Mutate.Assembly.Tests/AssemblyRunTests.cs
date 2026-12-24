using MutateNet.Core;
using MutateNet.Cpp;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Asm.Tests;

/// <summary>End to end on tests/fixtures/assembly-calculator. Skipped without CMake, the assemblers or an emulator.</summary>
public sealed class AssemblyRunTests : IDisposable
{
    private static readonly Dictionary<string, string> s_arm = new()
    {
        ["CMAKE_SYSTEM_NAME"] = "Linux",
        ["CMAKE_SYSTEM_PROCESSOR"] = "aarch64",
        ["CMAKE_C_COMPILER"] = "aarch64-linux-gnu-gcc",
        ["CMAKE_ASM_COMPILER"] = "aarch64-linux-gnu-gcc",
        ["CMAKE_CROSSCOMPILING_EMULATOR"] = "qemu-aarch64;-L;/usr/aarch64-linux-gnu",
    };

    private readonly string _root = Directory.CreateTempSubdirectory("mutate-assembly-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static void Need(params string[] programs)
    {
        foreach (string program in programs)
        {
            Assert.SkipWhen(ToolPath.Find(program, null, Environment.GetEnvironmentVariable) is null, $"{program} was not found.");
        }
    }

    private async Task<(CppLanguageModule Module, MutationBuildResult Result)> BuildAsync(string project, IReadOnlyDictionary<string, string>? variables = null, MutationFilter? filter = null)
    {
        CppEngine engine;
        try
        {
            engine = CppEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        var module = new CppLanguageModule(engine) { Variables = variables ?? new Dictionary<string, string>() };
        MutationBuildResult result = await module.BuildAsync(new MutationBuildRequest(project, Path.Combine(_root, "out"), filter ?? MutationFilter.All), TestContext.Current.CancellationToken);
        return (module, result);
    }

    private CppTestRunner Runner(CppLanguageModule module) => new(new CppTestRunnerOptions { Setup = module.Tests!, CoverageDirectory = Path.Combine(_root, "coverage") });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Verdicts_are_those_of_edits_made_by_hand(bool arm)
    {
        Need(arm ? ["aarch64-linux-gnu-gcc", "qemu-aarch64"] : ["nasm", "cc"]);
        Assert.SkipUnless(OperatingSystem.IsLinux() && (arm || System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.X64), "Needs Linux.");
        string project = HandEdits.Fixture("assembly-calculator");
        (CppLanguageModule module, MutationBuildResult result) = await BuildAsync(project, arm ? s_arm : null);
        Assert.Empty(result.Errors);
        Assert.Equal("assembly", result.Language);
        Assert.Equal(arm ? ["src/arm64/calculator.S"] : ["src/x64/arithmetic.S", "src/x64/search.s", "src/x64/vectors.asm"], result.Mutants.Select(m => m.FilePath).Distinct());
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.CompileError);
        Assert.Equal(arm ? [] : ["addl $7, RESULT"], result.Mutants.Where(m => m.Status == MutantStatus.Ignored).Select(m => m.OriginalText));

        await using (CppTestRunner runner = Runner(module))
        {
            await HandEdits.JudgeAsync(runner, result.Mutants, TestContext.Current.CancellationToken);
        }

        Assert.Contains(result.Mutants, m => m.Status == MutantStatus.HitLimit);
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.NoCoverage);

        string[] variables = arm ? [.. s_arm.Select(v => $"-D{v.Key}={v.Value}")] : [];
        IReadOnlyList<string> wrong = await HandEdits.CheckAsync(
            project,
            _root,
            result.Mutants,
            every: 4,
            copies: 2,
            async copy => Assert.True(await RunAsync(module.Engine.CMakePath, copy, ["-S", copy, "-B", Path.Combine(copy, "build"), "-DCMAKE_BUILD_TYPE=Debug", .. variables])),
            async copy => await RunAsync(module.Engine.CMakePath, copy, "--build", Path.Combine(copy, "build"))
                && await RunAsync(module.Engine.CTestPath, copy, "--test-dir", Path.Combine(copy, "build"), "--timeout", "10"));
        Assert.Empty(wrong);
    }

    private static async Task<bool> RunAsync(string program, string directory, params string[] arguments) =>
        (await ProcessRunner.RunAsync(program, arguments, directory, null, HandEdits.Limit, TestContext.Current.CancellationToken)).ExitCode == 0;

    private async Task<string> ProjectAsync(string assembly, string code)
    {
        Need("cc");
        Assert.SkipUnless(OperatingSystem.IsLinux() && System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.X64, "Needs Linux on x64.");
        string project = Path.Combine(_root, "project");
        Directory.CreateDirectory(Path.Combine(project, "tests"));
        await File.WriteAllTextAsync(Path.Combine(project, "CMakeLists.txt"), "cmake_minimum_required(VERSION 3.15)\nproject(mixed C ASM)\nenable_testing()\nadd_executable(t tests/main.c twice.c add.s)\nadd_test(NAME t COMMAND t)\n");
        await File.WriteAllTextAsync(Path.Combine(project, "add.s"), assembly);
        await File.WriteAllTextAsync(Path.Combine(project, "twice.c"), code);
        await File.WriteAllTextAsync(Path.Combine(project, "tests", "main.c"), "int add(int a, int b);\nint twice(int a);\nint main(void) { return add(2, 3) != 5 || twice(2) != 4; }\n");
        return project;
    }

    private const string Add = ".globl add\nadd:\n leal (%rdi), %eax\n addl %esi, %eax\n ret\n";
    private const string Twice = "int twice(int a) { return a * 2; }\n";

    [Fact]
    public async Task Assembly_that_a_variable_leaves_out_is_named_in_one_line()
    {
        string project = await ProjectAsync(Add, Twice);
        await File.WriteAllTextAsync(Path.Combine(project, "twice.s"), ".globl twice\ntwice:\n leal (%rdi,%rdi), %eax\n ret\n", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(project, "other.asm"), "add eax, 1\n", TestContext.Current.CancellationToken);
        string lists = Path.Combine(project, "CMakeLists.txt");
        string text = await File.ReadAllTextAsync(lists, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(lists, text.Replace("twice.c", "${TWICE}", StringComparison.Ordinal).Replace("enable_testing()", "set(TWICE twice.c CACHE STRING \"\")\nenable_testing()", StringComparison.Ordinal), TestContext.Current.CancellationToken);

        MutationBuildResult assembly = (await BuildAsync(project, new Dictionary<string, string> { ["TWICE"] = "twice.s" })).Result;
        Assert.Contains(assembly.Mutants, m => m.FilePath == "twice.s");
        Assert.Contains("Not mutated, because the build does not use it: other.asm", assembly.Warnings);

        // The variable is gone, although CMake keeps the build folder of the run before.
        MutationBuildResult c = (await BuildAsync(project)).Result;
        Assert.Empty(c.Errors);
        Assert.DoesNotContain(c.Mutants, m => m.FilePath == "twice.s");
        Assert.Contains("Not mutated, because the build does not use them: other.asm, twice.s", c.Warnings);
    }

    [Fact]
    public async Task C_and_assembly_are_mutated_in_one_run()
    {
        (CppLanguageModule module, MutationBuildResult result) = await BuildAsync(await ProjectAsync(Add, Twice));
        Assert.Empty(result.Errors);
        Assert.Equal("c", result.Language);
        Assert.Equal(Enumerable.Range(1, result.Mutants.Count), result.Mutants.Select(m => m.Id));
        Assert.Contains(result.Mutants, m => m.FilePath == "twice.c");
        Assert.Contains(result.Mutants, m => m.FilePath == "add.s");

        await using CppTestRunner runner = Runner(module);
        await HandEdits.JudgeAsync(runner, result.Mutants, TestContext.Current.CancellationToken);
        Assert.All(result.Mutants.Where(m => m.FilePath == "add.s"), m => Assert.Equal(MutantStatus.Killed, m.Status));
    }

    [Fact]
    public async Task A_mutant_the_assembler_refuses_is_a_compile_error()
    {
        // The file has a macro of its own with the name of the instruction a mutant uses.
        string assembly = ".macro subl a, b, c\n .error \"no\"\n.endm\n" + Add;
        (_, MutationBuildResult result) = await BuildAsync(await ProjectAsync(assembly, Twice));

        Assert.Empty(result.Errors);
        Mutant refused = Assert.Single(result.Mutants, m => m.Status == MutantStatus.CompileError);
        Assert.Equal("subl %esi, %eax", refused.ReplacementText);
        Assert.NotEmpty(refused.StatusReason!);
    }

    [Fact]
    public async Task A_filter_selects_files_and_mutators()
    {
        string project = await ProjectAsync(Add, Twice);
        (_, MutationBuildResult result) = await BuildAsync(project, filter: new MutationFilter { IncludeFiles = ["**/*.s"], ExcludeMutators = ["asm.number-increment"] });

        Assert.Empty(result.Errors);
        Assert.Equal("asm.add-to-sub", Assert.Single(result.Mutants).MutatorId);
        Assert.Equal("assembly", result.Language);
    }

    [Fact]
    public void A_key_changes_with_its_function_only()
    {
        MutantKey[] before = Keys("one:\n addl %eax, %ebx\n ret\ntwo:\n subl %eax, %ebx\n ret\n");
        MutantKey[] after = Keys("one:\n addl %eax, %ebx\n ret\ntwo:\n   nop\n subl %eax, %ebx\n ret\n");
        MutantKey[] data = Keys("one:\n addl %eax, %ebx\n ret\ntwo:\n subl %eax, %ebx\n ret\n.long 5\n");

        Assert.Equal(before[0], after[0]);
        Assert.NotEqual(before[1], after[1]);
        Assert.NotEqual(before[0], data[0]);

        MutantKey[] Keys(string text)
        {
            File.WriteAllText(Path.Combine(_root, "a.s"), text);
            var what = new AssemblyInstrumentation(_root, Path.Combine(_root, "keys"), MutationFilter.All, "x86_64", ObjectFormat.Elf);
            return [.. AssemblyInstrumenter.Instrument(what, 1, new HashSet<int>()).Mutants.Select(m => m.Key)];
        }
    }

    [Theory]
    [InlineData("riscv64", ObjectFormat.Elf, "a.s", ".text\n", "Assembly code for riscv64 is not mutated")]
    [InlineData("AMD64", ObjectFormat.Coff, "a.asm", ".code\nadd2 PROC\n ret\nadd2 ENDP\nEND", "a.asm is written for Microsoft's assembler")]
    [InlineData("AMD64", ObjectFormat.Coff, "a.s", ".text\n addl %eax, %ebx\n", "a.s is not mutated: on Windows")]
    public void Says_what_it_does_not_know(string processor, ObjectFormat format, string file, string text, string warning)
    {
        File.WriteAllText(Path.Combine(_root, file), text);
        TreeOutput output = AssemblyInstrumenter.Instrument(new AssemblyInstrumentation(_root, _root, MutationFilter.All, processor, format), 1, new HashSet<int>());

        Assert.Empty(output.Mutants);
        Assert.StartsWith(warning, Assert.Single(output.Warnings), StringComparison.Ordinal);
    }
}

using System.Text;
using MutateNet.Core;
using MutateNet.Tree;

namespace MutateNet.Asm.Tests;

/// <summary>Which files are mutated, what is written of them, and which mutants a build used.</summary>
public sealed class AssemblyInstrumenterTests : IDisposable
{
    private const string Add = "f:\n addl $1, %eax\n";
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-asm-files-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Project => Path.Combine(_root, "project");

    private string Output => Path.Combine(_root, "out");

    private void Write(string file, string text = Add) => Write(file, Encoding.UTF8.GetBytes(text));

    private void Write(string file, byte[] bytes)
    {
        string path = Path.Combine(Project, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private TreeOutput Instrument(MutationFilter? filter = null, string processor = "x86_64", ObjectFormat format = ObjectFormat.Elf, int firstId = 1, params int[] skip) =>
        AssemblyInstrumenter.Instrument(new AssemblyInstrumentation(Project, Output, filter ?? MutationFilter.All, processor, format), firstId, new HashSet<int>(skip));

    [Theory]
    [InlineData("a.s", true)]
    [InlineData("a.S", true)]
    [InlineData("a.sx", true)]
    [InlineData("a.asm", true)]
    [InlineData("a.NASM", true)]
    [InlineData("a.inc", true)]
    [InlineData("a.MAC", true)]
    [InlineData("a.c", false)]
    [InlineData("s", false)]
    public void Code_is_told_by_its_extension(string file, bool expected) => Assert.Equal(expected, AssemblyInstrumenter.IsCode(file));

    [Fact]
    public void Takes_the_projects_own_files_in_order()
    {
        string[] own = ["b.sx", "a.s", "src/deep/c.asm", "src/d.nasm", "src/E.S", "src/mine.s"];
        string[] others =
        [
            "a.inc", "a.mac", "a.c", ".git/a.s", ".mutate/a.s", ".gradle/a.s", ".idea/a.s", ".vs/a.s", ".vscode/a.s", "node_modules/a.s", "x/test/a.s", "x/tests/a.s", "x/testing/a.s", "x/a_test.s", "x/a_tests.s", "x/a_unittest.s",
            "x/test_a.s", "x/aTest.s", "x/aTests.s", "x/third_party/a.s", "x/thirdparty/a.s", "x/3rdparty/a.s", "x/external/a.s", "x/extern/a.s", "x/vendor/a.s", "x/_deps/a.s", "x/build/a.s", "x/cmake-build-debug/a.s", "x/CMakeFiles/a.s",
            "x/examples/a.s", "x/benchmark/a.s", "x/benchmarks/a.s", "x/out/CMakeCache.txt", "x/out/a.s",
        ];
        foreach (string file in own.Concat(others))
        {
            Write(file);
        }

        Directory.CreateSymbolicLink(Path.Combine(Project, "linked"), Path.Combine(Project, "src"));

        TreeOutput output = Instrument(firstId: 5);

        Assert.Equal(["a.s", "b.sx", "src/E.S", "src/d.nasm", "src/deep/c.asm", "src/mine.s"], output.Mutants.Select(m => m.FilePath));
        Assert.Equal([5, 6, 7, 8, 9, 10], output.Mutants.Select(m => m.Id));
        Assert.Equal(output.Mutants.Select(m => m.FilePath), output.Placed.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(output.Placed.Keys.Order(StringComparer.Ordinal), Directory.EnumerateFiles(Output, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Output, f).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Empty(output.Warnings);
        Assert.Empty(output.Errors);
    }

    [Fact]
    public void The_filter_picks_files_and_mutators()
    {
        Write("a.s", "f:\n addl $1, %eax\n negl %eax\n");
        Write("b/b.s");
        Write("b/c.s");
        Write("d/d.s");

        Assert.Equal(["a.s", "b/b.s"], Instrument(new MutationFilter { IncludeFiles = ["a.s", "b/*"], ExcludeFiles = ["d/*", "b/c.s"], ExcludeMutators = ["asm.neg-removal"] }).Mutants.Select(m => m.FilePath));
        TreeOutput none = Instrument(new MutationFilter { ExcludeMutators = ["asm.*"] });
        Assert.Empty(none.Mutants);
        Assert.Empty(none.Placed);
    }

    [Fact]
    public void One_file_that_cannot_be_mutated_does_not_stop_the_others()
    {
        Write("a.s", [.. "f:\n addl $1, %eax # "u8, 0xe9]);
        Write("b.asm", ".code\nadd2 PROC\n ret\nadd2 ENDP\n");
        Write("c.s", "nop\n");
        Write("d.s", [0xef, 0xbb, 0xbf, .. Encoding.UTF8.GetBytes(Add)]);

        TreeOutput output = Instrument();

        Assert.Equal(["a.s is not UTF-8 text and is not mutated.", "b.asm is written for Microsoft's assembler and is not mutated: mutate.net knows the GNU assembler and NASM."], output.Warnings);
        Mutant mutant = Assert.Single(output.Mutants);
        Assert.Equal(("d.s", 1), (mutant.FilePath, mutant.Id));
        Assert.Equal(["d.s"], output.Placed.Keys);
        Assert.StartsWith("f:", File.ReadAllText(Path.Combine(Output, "d.s")), StringComparison.Ordinal);
        Assert.Equal((byte)'f', File.ReadAllBytes(Path.Combine(Output, "d.s"))[0]);
    }

    [Theory]
    [InlineData("x86_64")]
    [InlineData("amd64")]
    [InlineData("X64")]
    [InlineData("aarch64")]
    [InlineData("ARM64")]
    public void A_file_of_the_other_assembler_is_left_to_its_own_build(string processor)
    {
        bool arm = processor.StartsWith('a') && processor != "amd64" || processor == "ARM64";
        Write("a.asm", "section .text\nf: add eax, 1\n");
        Write("b.s", arm ? "f: add x0, x0, #1\n" : Add);

        TreeOutput output = Instrument(processor: processor);

        Assert.Equal(arm ? ["b.s"] : ["a.asm", "b.s"], output.Mutants.Select(m => m.FilePath));
        Assert.Empty(output.Warnings);

        TreeOutput windows = Instrument(processor: "AMD64", format: ObjectFormat.Coff);
        Assert.Equal(["a.asm"], windows.Mutants.Select(m => m.FilePath));
        Assert.Equal(["b.s is not mutated: on Windows, mutate.net knows NASM only."], windows.Warnings);
    }

    [Fact]
    public void The_kinds_of_files_that_cannot_be_mutated_on_Windows_do_not_stop_the_others()
    {
        Write("a.s");
        Write("b.asm", "section .text\nf: add eax, 1\n");

        Assert.Equal(["b.asm"], Instrument(format: ObjectFormat.Coff).Mutants.Select(m => m.FilePath));
    }

    [Fact]
    public void Without_files_the_processor_does_not_matter()
    {
        Directory.CreateDirectory(Project);

        TreeOutput output = Instrument(processor: "riscv64");

        Assert.Empty(output.Mutants);
        Assert.Empty(output.Errors);
        Assert.Empty(output.Warnings);
        Assert.Empty(output.Placed);

        Write("a.s");
        TreeOutput unknown = Instrument(processor: "riscv64");
        Assert.Equal(["Assembly code for riscv64 is not mutated: mutate.net knows x86-64 and AArch64."], unknown.Warnings);
        Assert.Empty(unknown.Errors);
    }

    [Fact]
    public void Only_a_file_for_the_preprocessor_has_its_lines()
    {
        const string Text = "#define X \\\n  addl $1, %eax\nf:\n negl %eax\n";
        Write("a.S", Text);
        Write("b.s", Text);
        Write("c.sx", Text);

        Assert.Equal([("a.S", "negl %eax"), ("b.s", "addl $1, %eax"), ("b.s", "negl %eax"), ("c.sx", "negl %eax")], Instrument().Mutants.Select(m => (m.FilePath, m.OriginalText)));
    }

    [Fact]
    public void A_mutant_says_where_it_is_and_what_it_does()
    {
        Write("a.s", "f:\n\taddl $1, %eax\n  g: negl %eax\n");

        TreeOutput output = Instrument();

        Assert.Equal(
            [
                (1, "asm.add-to-sub", "Replace an addition with a subtraction (x64 add, Arm64 fadd, vectors too)", new SourceLocation(2, 2, 2, 15, 4, 13), "addl $1, %eax", "subl $1, %eax", MutantStatus.Pending),
                (2, "asm.neg-removal", "Remove a negation", new SourceLocation(3, 6, 3, 15, 23, 9), "negl %eax", "nop", MutantStatus.Pending),
            ],
            output.Mutants.Select(m => (m.Id, m.MutatorId, m.Description, m.Location, m.OriginalText, m.ReplacementText, m.Status)));
    }

    [Fact]
    public void A_mutant_that_is_skipped_stays_in_the_list_but_not_in_the_file()
    {
        Write("a.s", "f:\n addl $1, %eax\n negl %eax\n");

        TreeOutput output = Instrument(skip: 1);

        Assert.Equal([1, 2], output.Mutants.Select(m => m.Id));
        Assert.Equal([2], output.Placed["a.s"].Select(p => p.Id));
        Assert.DoesNotContain("subl", File.ReadAllText(Path.Combine(Output, "a.s")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_that_stays_the_same_is_not_written_again()
    {
        Write("a.s");
        Instrument();
        string written = Path.Combine(Output, "a.s");
        string text = File.ReadAllText(written);
        DateTime before = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(written, before);

        Instrument();
        Assert.Equal(before, File.GetLastWriteTimeUtc(written));

        File.WriteAllText(written, "old");
        Instrument();
        Assert.Equal(text, File.ReadAllText(written));
    }

    [Fact]
    public void A_key_depends_on_the_function_and_on_the_code_outside_of_functions()
    {
        MutantKey[] keys = Keys("one: first:\n addl $1, %eax\n addl $1, %eax\n.L1:\n negl %eax\ntwo:\n addl $1, %eax\n");
        Assert.Equal(4, keys.Distinct().Count());

        // Code in front of the function, and in another one, changes nothing.
        Assert.Equal(keys[3], Keys("one: first:\n nop\n addl $1, %eax\n addl $1, %eax\n.L1:\n negl %eax\ntwo:\n addl $1, %eax\n")[3]);
        Assert.Equal(keys[..3], Keys("one: first:\n addl $1, %eax\n addl $1, %eax\n.L1:\n negl %eax\ntwo:\n nop\n addl $1, %eax\n")[..3]);
        // A macro can stand for anything; so can the name of the function, its other labels and its code.
        Assert.NotEqual(keys[3], Keys("one: first:\n addl $1, %eax\n addl $1, %eax\n.L1:\n negl %eax\n.macro m\n nop\n.endm\ntwo:\n addl $1, %eax\n")[3]);
        Assert.NotEqual(keys[0], Keys("other: first:\n addl $1, %eax\n addl $1, %eax\n.L1:\n negl %eax\ntwo:\n addl $1, %eax\n")[0]);
        Assert.NotEqual(keys[0], Keys("one: first:\n addl $1, %eax\n addl $1, %eax\n.L2:\n negl %eax\ntwo:\n addl $1, %eax\n")[0]);
        Assert.NotEqual(keys[0], Keys("one: first:\n addl $1, %eax\n addl $1, %eax\n.L1:\n negl %ebx\ntwo:\n addl $1, %eax\n")[0]);

        MutantKey[] Keys(string text)
        {
            Write("a.s", text);
            return [.. Instrument().Mutants.Select(m => m.Key)];
        }
    }

    [Fact]
    public void A_mutant_stays_when_an_object_file_has_its_mark()
    {
        string build = Path.Combine(_root, "build");
        Directory.CreateDirectory(Path.Combine(build, "deep"));
        File.WriteAllBytes(Path.Combine(build, "deep", "a.o"), [0xff, .. Encoding.ASCII.GetBytes("x" + AssemblyPlacer.Mark([1, 12]) + "y"), 0]);
        File.WriteAllText(Path.Combine(build, "b.obj"), AssemblyPlacer.Mark([4]));
        File.WriteAllText(Path.Combine(build, "c.a"), AssemblyPlacer.Mark([2, 5]));
        Mutant[] mutants =
        [
            Mutant(1, "a.s"), Mutant(2, "a.s"), Mutant(12, "a.s"), Mutant(3, "a.s", MutantStatus.CompileError),
            Mutant(4, "b.s"), Mutant(5, "c.s"), Mutant(6, "d.s", MutantStatus.CompileError), Mutant(7, "d.s"),
        ];

        (IReadOnlyList<Mutant> kept, IReadOnlyList<string> unused) = AssemblyInstrumenter.KeepAssembled(mutants, build);

        Assert.Equal(["c.s"], unused);
        Assert.Equal([1, 2, 12, 3, 4, 6, 7], kept.Select(m => m.Id));
        Assert.Equal(
            [MutantStatus.Pending, MutantStatus.Ignored, MutantStatus.Pending, MutantStatus.CompileError, MutantStatus.Pending, MutantStatus.CompileError, MutantStatus.Ignored],
            kept.Select(m => m.Status));
        Assert.Equal([null, "This build does not assemble the code: an #if or %if leaves it out."], kept.Take(2).Select(m => m.StatusReason));
    }

    [Fact]
    public void Without_mutants_the_build_is_not_read()
    {
        (IReadOnlyList<Mutant> kept, IReadOnlyList<string> unused) = AssemblyInstrumenter.KeepAssembled([], Path.Combine(_root, "missing"));

        Assert.Empty(kept);
        Assert.Empty(unused);
    }

    [Fact]
    public void Nothing_runs_without_its_arguments()
    {
        Assert.Throws<ArgumentNullException>("what", () => AssemblyInstrumenter.Instrument(null!, 1, new HashSet<int>()));
        Assert.Throws<ArgumentNullException>("skip", () => AssemblyInstrumenter.Instrument(new AssemblyInstrumentation(_root, _root, MutationFilter.All, "x64", ObjectFormat.Elf), 1, null!));
        Assert.Throws<ArgumentNullException>("mutants", () => AssemblyInstrumenter.KeepAssembled(null!, _root));
    }

    private static Mutant Mutant(int id, string file, MutantStatus status = MutantStatus.Pending) => new()
    {
        Id = id,
        Key = new MutantKey((ulong)id),
        MutatorId = "asm.add-to-sub",
        Description = "add to sub",
        FilePath = file,
        Location = new SourceLocation(1, 1, 1, 2, 0, 1),
        OriginalText = "a",
        ReplacementText = "b",
        Status = status,
    };
}

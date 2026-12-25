using System.Text;
using MutateNet.Core.Tests;
using MutateNet.Tree;

namespace MutateNet.Asm.Tests;

/// <summary>Instrumented files as they are written; the files are in the Approved folder.</summary>
public sealed class AssemblyPlacerTests
{
    private const string Att = """
        	.text
        outer:	addl $1, %eax	# é is two bytes
        	cmpl %esi, %edi
        	jl .Lless
        	loop outer
        	jrcxz outer
        	jmp short outer
        .Lless:	lock incl (%rdi); nop
        Local:
        	movl $0, (%rdi)
        	ret
        1:	jecxz 1b
        inner:
        	subq %rsi, %rax
        	.end
        	addl $1, %eax
        """;

    private const string Intel = """
        	.intel_syntax noprefix
        f:	add eax, 1
        	jl short f
        	ret
        """;

    private const string Nasm = """
        	section .text
        f:	add eax, 1 ; more
        	jne short .next
        	jmp short   .next
        	loopne f
        .next:	mov [rdi], eax
        	[section .text.other exec]
        g:	sub eax, 1
        	ret
        """;

    private const string Arm = """
        	.text
        f:	add x0, x0, #1
        	tbz x0, #3, f
        	tbnz x0, #3, 1f
        	cbz x0, f
        Lfar:	str x0, [x1]
        1:	ret
        g:	mov x0, #1
        	b.lt g
        	tbz x0, #3
        """;

    [Theory]
    [InlineData("gnu-elf", Att, Processor.X64, ObjectFormat.Elf, false)]
    [InlineData("gnu-macos", Att, Processor.X64, ObjectFormat.MachO, false)]
    [InlineData("intel-elf", Intel, Processor.X64, ObjectFormat.Elf, false)]
    [InlineData("nasm-elf", Nasm, Processor.X64, ObjectFormat.Elf, true)]
    [InlineData("nasm-windows", Nasm, Processor.X64, ObjectFormat.Coff, true)]
    [InlineData("nasm-macos", Nasm, Processor.X64, ObjectFormat.MachO, true)]
    [InlineData("arm64-elf", Arm, Processor.Arm64, ObjectFormat.Elf, false)]
    [InlineData("arm64-macos", Arm, Processor.Arm64, ObjectFormat.MachO, false)]
    public void Every_mutant_stands_next_to_the_original(string name, string text, Processor processor, ObjectFormat format, bool nasm)
    {
        var target = new AssemblyTarget(processor, format, nasm, Preprocessed: false);
        text = text.ReplaceLineEndings("\n");
        IReadOnlyList<Statement> code = AssemblySyntax.Read(text, target);
        (int, AssemblyMutation)[] mutants = [.. Enumerable.Range(0, code.Count).SelectMany(i => AssemblyMutators.Find(code, i, processor).Select(c => new AssemblyMutation(i, c))).Select((m, i) => (i + 7, m))];

        PlacedFile placed = AssemblyPlacer.Place(text, code, mutants, target);

        byte[] bytes = Encoding.UTF8.GetBytes(placed.Text);
        Assert.All(placed.Placed.Zip(mutants), p =>
        {
            Assert.Multiple(
                () => p.First.Id.ShouldBe(p.Second.Item1),
                () => Encoding.UTF8.GetString(bytes[p.First.Site]).ShouldStartWith("\t", Case.Sensitive));
        });
        string ranges = string.Concat(placed.Placed.Select(p => $"{p.Id}: code {p.Code} [{Encoding.UTF8.GetString(bytes[p.Code]).ReplaceLineEndings("\\n")}] site {p.Site} member {p.Member} [{First(bytes[p.Member])}]\n"));
        Approved.Matches($"placed-{name}.txt", placed.Text + "\n=== places\n" + ranges);

        static string First(byte[] member) => Encoding.UTF8.GetString(member).Split('\n')[0];
    }

    [Theory]
    [InlineData("lock incl (%rdi)", "lock ", "incl")]
    [InlineData("nop", "lock ", "nop")]
    [InlineData("nop lock ", "lock ", "nop")]
    [InlineData("RET", "", "ret")]
    public void The_name_of_an_instruction_comes_after_its_prefix(string text, string prefix, string expected) => AssemblyPlacer.FirstWord(text, prefix).ShouldBe(expected);

    [Fact]
    public void A_file_without_mutants_stays_as_it_is()
    {
        var target = new AssemblyTarget(Processor.X64, ObjectFormat.Elf, Nasm: false, Preprocessed: false);

        PlacedFile placed = AssemblyPlacer.Place(Att, AssemblySyntax.Read(Att, target), [], target);

        Assert.Multiple(
            () => placed.Text.ShouldBe(Att),
            () => placed.Placed.ShouldBeEmpty());
    }

    [Theory]
    [InlineData("f", ObjectFormat.Elf, true)]
    [InlineData("Lf", ObjectFormat.Elf, true)]
    [InlineData("Lf", ObjectFormat.MachO, false)]
    [InlineData("fL", ObjectFormat.MachO, true)]
    [InlineData(".f", ObjectFormat.Elf, false)]
    [InlineData("1", ObjectFormat.Elf, false)]
    public void A_function_is_told_by_its_label(string label, ObjectFormat format, bool expected) =>
        AssemblyPlacer.IsFunction(label, new AssemblyTarget(Processor.X64, format, Nasm: false, Preprocessed: false)).ShouldBe(expected);
}

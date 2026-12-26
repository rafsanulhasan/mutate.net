namespace MutateNet.Asm.Tests;

public sealed class AssemblyMutatorTests
{
    private static readonly AssemblyTarget s_gnu = new(Processor.X64, ObjectFormat.Elf, Nasm: false, Preprocessed: false);
    private static readonly AssemblyTarget s_preprocessed = s_gnu with { Preprocessed = true };
    private static readonly AssemblyTarget s_nasm = s_gnu with { Nasm = true };
    private static readonly AssemblyTarget s_arm = s_gnu with { Processor = Processor.Arm64 };

    /// <summary>The changes of the last instruction, as "id: text".</summary>
    private static string[] Changes(string text, AssemblyTarget target)
    {
        IReadOnlyList<Statement> code = AssemblySyntax.Read(text, target);
        int last = Enumerable.Range(0, code.Count).LastOrDefault(i => code[i].Mnemonic.Length > 0, -1);
        return last < 0 ? [] : [.. AssemblyMutators.Find(code, last, target.Processor).Select(c => $"{c.MutatorId["asm.".Length..]}: {c.Text}")];
    }

    [Theory]
    [InlineData("addq $8, %rdi", "add-to-sub: subq $8, %rdi")]
    [InlineData("lock addl $1, (%rdi)", "add-to-sub: lock subl $1, (%rdi)")]
    [InlineData("subb %al, %bl", "sub-to-add: addb %al, %bl")]
    [InlineData("adcq %rcx, 8(%rdi)", "add-to-sub: sbbq %rcx, 8(%rdi)")]
    [InlineData("incl %eax", "inc-to-dec: decl %eax")]
    [InlineData("imulq %rdi, %rax", "mul-to-add: addq %rdi, %rax")]
    [InlineData("imulq $12, %rdi, %rax", "number-increment: imulq $13, %rdi, %rax")]
    [InlineData("idivl %ecx", "div-to-mul: imull %ecx")]
    [InlineData("orl %eax, %edx", "or-to-and: andl %eax, %edx")]
    [InlineData("xorl %eax, %edx", "xor-to-and: andl %eax, %edx")]
    [InlineData("shll %cl, %eax", "shl-to-shr: shrl %cl, %eax")]
    [InlineData("sarq $3, %rax", "sar-to-shr: shrq $3, %rax")]
    [InlineData("roll $3, %eax", "rol-to-ror: rorl $3, %eax")]
    [InlineData("negq %rax", "neg-removal: nop")]
    [InlineData("notl %eax", "not-removal: nop")]
    [InlineData("mulsd %xmm1, %xmm0", "mul-to-div: divsd %xmm1, %xmm0")]
    [InlineData("vaddps %ymm1, %ymm0, %ymm2", "add-to-sub: vsubps %ymm1, %ymm0, %ymm2")]
    [InlineData("pminub %xmm1, %xmm0", "min-to-max: pmaxub %xmm1, %xmm0")]
    [InlineData("psubsw %xmm1, %xmm0", "sub-to-add: paddsw %xmm1, %xmm0")]
    [InlineData("vfmadd231sd %xmm1, %xmm0, %xmm2", "add-to-sub: vfmsub231sd %xmm1, %xmm0, %xmm2")]
    [InlineData("jl 1f", "condition-negate: jge 1f", "condition-boundary: jle 1f")]
    [InlineData("je .Lend", "condition-negate: jne .Lend")]
    [InlineData("cmovll %esi, %eax", "condition-negate: cmovgel %esi, %eax")]
    [InlineData("setb %al", "condition-negate: setae %al", "condition-boundary: setbe %al")]
    [InlineData("addq %rax, %rbx\njb 1f", "condition-negate: jae 1f")]
    [InlineData("testl %eax, %eax\njs 1f", "condition-negate: jns 1f", "condition-boundary: jle 1f")]
    [InlineData("movslq %edi, %rax", "sign-to-zero-extend: movl %edi, %eax")]
    [InlineData("movslq (%rdi), %r9", "sign-to-zero-extend: movl (%rdi), %r9d")]
    [InlineData("movzbl (%rdi), %eax", "zero-to-sign-extend: movsbl (%rdi), %eax")]
    [InlineData("cqto", "sign-to-zero-extend: movl $0, %edx")]
    [InlineData("movl $1, %eax", "number-increment: movl $2, %eax")]
    [InlineData("movq $-1, %rax", "number-increment: movq $0, %rax")]
    [InlineData("xorl %eax, %eax", "number-increment: mov $1, %eax")]
    [InlineData("leaq (%rdi,%rsi), %rax", "number-increment: leaq 1(%rdi,%rsi), %rax")]
    [InlineData("leaq -8(%rdi), %rax", "number-increment: leaq -7(%rdi), %rax")]
    [InlineData("movq %rax, 8(%rdi)", "store-removal: nop")]
    [InlineData("movl $0, (%rdi)", "store-removal: nop", "number-increment: movl $1, (%rdi)")]
    [InlineData("call helper@PLT", "call-removal: nop")]
    [InlineData("callq *%rax", "call-removal: nop")]
    public void Changes_ATT_instructions(string code, params string[] expected) => Assert.Equal(expected, Changes(code, s_gnu));

    [Theory]
    [InlineData("add rdi, 8", "add-to-sub: sub rdi, 8")]
    [InlineData("ADD RDI, 8", "add-to-sub: sub RDI, 8")]
    [InlineData("imul rax, rdi, 12", "number-increment: imul rax, rdi, 13")]
    [InlineData("mov eax, 0x1f", "number-increment: mov eax, 0x20")]
    [InlineData("mov [rdi], eax", "store-removal: nop")]
    [InlineData("movsd qword [rdi+8], xmm0", "store-removal: nop")]
    [InlineData("jnz short .next", "condition-negate: jz short .next")]
    [InlineData("lea rax, [rdi + rsi*8 - 8]", "number-increment: lea rax, [rdi + rsi*8 - 8+1]")]
    [InlineData("movsxd rax, dword [rdi]", "sign-to-zero-extend: mov eax, dword [rdi]")]
    [InlineData("cdqe", "sign-to-zero-extend: mov eax, eax")]
    [InlineData("vpaddd ymm0, ymm1, ymm2", "add-to-sub: vpsubd ymm0, ymm1, ymm2")]
    public void Changes_NASM_instructions(string code, params string[] expected) => Assert.Equal(expected, Changes(code, s_nasm));

    [Theory]
    [InlineData("add x0, x1, #8", "add-to-sub: sub x0, x1, #8")]
    [InlineData("add v0.4s, v1.4s, v2.4s", "add-to-sub: sub v0.4s, v1.4s, v2.4s")]
    [InlineData("madd x0, x1, x2, x3", "add-to-sub: msub x0, x1, x2, x3")]
    [InlineData("mul w0, w1, w2", "mul-to-add: add w0, w1, w2")]
    [InlineData("sdiv x0, x1, x2", "div-to-mul: mul x0, x1, x2")]
    [InlineData("fmul d0, d1, d2", "mul-to-div: fdiv d0, d1, d2")]
    [InlineData("asr w0, w0, #1", "sar-to-shr: lsr w0, w0, #1")]
    [InlineData("b.lt 1f", "condition-negate: b.ge 1f", "condition-boundary: b.le 1f")]
    [InlineData("blt 1f", "condition-negate: bge 1f", "condition-boundary: ble 1f")]
    [InlineData("adds x0, x0, x1\nb.cs 1f", "condition-negate: b.cc 1f")]
    [InlineData("cset w0, gt", "condition-negate: cset w0, le", "condition-boundary: cset w0, ge")]
    [InlineData("csel w0, w1, w2, lo", "condition-negate: csel w0, w1, w2, hs")]
    [InlineData("cbz x0, .Lend", "condition-negate: cbnz x0, .Lend")]
    [InlineData("tbnz x0, #63, .Lend", "condition-negate: tbz x0, #63, .Lend")]
    [InlineData("neg x0, x1", "neg-removal: mov x0, x1")]
    [InlineData("mov x0, #-1", "number-increment: mov x0, #0")]
    [InlineData("ldrsw x0, [x1, #4]", "sign-to-zero-extend: ldr w0, [x1, #4]")]
    [InlineData("sxtw x0, w1", "sign-to-zero-extend: mov w0, w1")]
    [InlineData("ldrb w0, [x1], #1", "zero-to-sign-extend: ldrsb w0, [x1], #1")]
    [InlineData("str x0, [x1, #8]", "store-removal: nop")]
    [InlineData("bl helper", "call-removal: nop")]
    public void Changes_Arm64_instructions(string code, params string[] expected) => Assert.Equal(expected, Changes(code, s_arm));

    [Theory]
    [InlineData("subq $24, %rsp")] // the stack has to stay in order
    [InlineData("andq $-16, %rsp")]
    [InlineData("movq %rax, -8(%rbp)")]
    [InlineData("movq %rax, 8(%rsp)")]
    [InlineData("leaq 16(%rsp), %rdi")]
    [InlineData("leaq table(%rip), %rdi")]
    [InlineData("pxor %xmm0, %xmm0")]
    [InlineData("vpxor %xmm1, %xmm1, %xmm0")]
    [InlineData("testl %eax, %eax")]
    [InlineData("andl %eax, %eax")]
    [InlineData("jmp . + 4")]
    [InlineData("je . + 4")]
    [InlineData("jo 1f")]
    [InlineData("call abort@PLT")]
    [InlineData("call __tls_get_addr@PLT")]
    [InlineData("addq counter@gottpoff(%rip), %rax")]
    [InlineData("movq $table, %rax")]
    [InlineData("rep\nmovsb")]
    [InlineData("lock\naddl $1, (%rdi)")]
    [InlineData("my_macro %rax, 1")]
    [InlineData("movl $010, %eax")]
    [InlineData(".macro twice\naddl %eax, %eax\n.endm")]
    [InlineData(".rept 3\naddl %ebx, %eax\n.endr")]
    [InlineData(".code32\naddl %ebx, %eax")]
    public void Leaves_ATT_instructions_alone(string code) => Assert.Empty(Changes(code, s_gnu));

    [Theory]
    [InlineData("sub rsp, 8")]
    [InlineData("mov rax, table")]
    [InlineData("lea rax, [table]")]
    [InlineData("lea rax, [rel table]")]
    [InlineData("jne $+5")]
    [InlineData("%macro twice 0\nadd eax, eax\n%endmacro")]
    [InlineData("%rep 3\nadd eax, ebx\n%endrep")]
    [InlineData("bits 32\nadd eax, ebx")]
    [InlineData("add eax, \\\n  ebx")]
    public void Leaves_NASM_instructions_alone(string code) => Assert.Empty(Changes(code, s_nasm));

    [Theory]
    [InlineData("sub sp, sp, #32")]
    [InlineData("add x29, sp, #16")]
    [InlineData("add x0, x0, :lo12:table")]
    [InlineData("str x0, [sp, #16]")]
    [InlineData("str x0, [x1, #8]!")]
    [InlineData("str x0, [x1], #8")]
    [InlineData("stp x0, x1, [sp, #-16]!")]
    [InlineData("eor x0, x0, x0")]
    [InlineData("orr x0, xzr, x1")]
    [InlineData("fmul v0.4s, v1.4s, v2.s[0]")]
    [InlineData("b.vs 1f")]
    [InlineData("bic x0, x1, x2")]
    [InlineData("b 1b")]
    [InlineData("bl abort")]
    public void Leaves_Arm64_instructions_alone(string code) => Assert.Empty(Changes(code, s_arm));

    [Theory]
    [InlineData("cmp")]
    [InlineData("sub")]
    [InlineData("comisd")]
    [InlineData("comiss")]
    [InlineData("ucomisd")]
    [InlineData("ucomiss")]
    [InlineData("vcomisd")]
    [InlineData("vcomiss")]
    [InlineData("vucomisd")]
    [InlineData("vucomiss")]
    public void Below_means_less_after_a_comparison_only(string comparison)
    {
        string[] negated = ["condition-negate: jae 1f"], both = [.. negated, "condition-boundary: jbe 1f"];

        Assert.Multiple(
            () => Changes($"testq %rax, %rax\n{comparison} %xmm1, %xmm0\njb 1f", s_gnu).ShouldBe(both),
            () => Changes($"{comparison} %xmm1, %xmm0\ntestq %rax, %rax\njb 1f", s_gnu).ShouldBe(negated));
    }

    [Theory]
    [InlineData("cmp")]
    [InlineData("ccmp")]
    [InlineData("fcmp")]
    [InlineData("fcmpe")]
    [InlineData("fccmp")]
    [InlineData("subs")]
    public void Lower_means_less_after_a_comparison_only(string comparison)
    {
        string[] negated = ["condition-negate: b.hs f"], both = [.. negated, "condition-boundary: b.ls f"];

        Assert.Multiple(
            () => Changes($"ands x0, x0, x1\n{comparison} x1, x2\nb.lo f", s_arm).ShouldBe(both),
            () => Changes($"{comparison} x1, x2\nands x0, x0, x1\nb.lo f", s_arm).ShouldBe(negated),
            () => Changes("ands x0, x0, x1\ncset w0, LO", s_arm).ShouldBe(["condition-negate: cset w0, hs"]));
    }

    [Theory]
    [InlineData("vmovntps %ymm0, (%rdi)", false)]
    [InlineData("jneq f", false)]
    [InlineData("mov edi, 5\nmov di, ax", true)]
    [InlineData("mov ecx, 5\nmov cl, dl", true)]
    public void Numbers_and_stores_that_others_need_stay(string text, bool nasm)
    {
        IReadOnlyList<Statement> code = AssemblySyntax.Read(text, nasm ? s_nasm : s_gnu);

        AssemblyMutators.Find(code, 0, Processor.X64).ShouldBeEmpty();
    }

    [Fact]
    public void A_store_through_a_segment_is_a_store() => Changes("movq %rax, %fs:(%rdi)", s_gnu).ShouldBe(["store-removal: nop"]);

    /// <summary>Statements as "prefix|mnemonic|operands", or their text when they are no instruction.</summary>
    [Theory]
    [InlineData("nop\n   ", "|nop|")]
    [InlineData("rep movsb", "rep |movsb|")]
    [InlineData("lock   repe\tcmpsb  ", "lock   repe\t|cmpsb|")]
    [InlineData("nop // more \\\n ret", "|nop|", "|ret|")]
    [InlineData("  /* why */ ret", "|ret|")]
    [InlineData("/*/ a */ nop", "|nop|")]
    [InlineData("nop /* never closed", "|nop|")]
    [InlineData("movb $'\\'';ret", "|movb|$'\\''", "|ret|")]
    [InlineData("movb $'a;ret", "|movb|$'a", "|ret|")]
    [InlineData("cmpb $'a", "|cmpb|$'a")]
    [InlineData("nop; # c \\\n ret", "|nop|", "|ret|")]
    [InlineData("# c \\\n ret\n nop", "# c \\\n ret", "|nop|")]
    [InlineData(".ascii \"never closed", ".ascii \"never closed")]
    public void Odd_lines_are_read_as_the_assembler_does(string text, params string[] expected) =>
        AssemblySyntax.Read(text, s_preprocessed).Select(s => s.Mnemonic.Length == 0 ? s.Text : $"{s.Prefix}|{s.Mnemonic}|{string.Join(' ', s.Operands)}").ShouldBe(expected);

    [Fact]
    public void A_statement_has_nothing_that_is_not_said()
    {
        var statement = new Statement { Start = 0, End = 0, Text = "" };

        Assert.Multiple(
            () => statement.Labels.ShouldBeEmpty(),
            () => statement.Operands.ShouldBeEmpty(),
            () => (statement.Prefix, statement.Mnemonic, statement.Section, statement.Intel, statement.Open).ShouldBe(("", "", "", false, false)));
    }

    [Fact]
    public void The_number_of_a_system_call_stays()
    {
        // Another system call could delete a file or stop a process.
        Assert.Empty(First("movl $87, %eax\nmovq %rdi, %rsi\nsyscall", s_gnu));
        Assert.Empty(First("xorl %eax, %eax\nsyscall", s_gnu));
        Assert.Empty(First("mov eax, 60\nsyscall", s_nasm));
        Assert.Empty(First("mov x8, #93\nsvc #0", s_arm));
        Assert.NotEmpty(First("mov x0, #93\nsvc #0", s_arm));
        Assert.NotEmpty(First("movl $87, %eax\nret\nsyscall", s_gnu));

        static IEnumerable<Change> First(string text, AssemblyTarget target) => AssemblyMutators.Find(AssemblySyntax.Read(text, target), 0, target.Processor);
    }

    [Fact]
    public void A_number_nobody_can_see_stays()
    {
        Assert.Empty(AssemblyMutators.Find(AssemblySyntax.Read("xorl %eax, %eax\ncmpl %esi, %edi\nsetl %al", s_gnu), 0, Processor.X64));
        Assert.Empty(AssemblyMutators.Find(AssemblySyntax.Read("xorl %eax, %eax\ncall printf", s_gnu), 0, Processor.X64));
    }

    [Fact]
    public void Reads_statements_labels_and_comments()
    {
        const string Text = """
            #define X \
              addl %eax, %ebx
            /* addl %eax, %ebx
               addl %eax, %ebx */
            one: two: addl %eax, %ebx; subl $';', %ebx # incl %eax
            movb $'"', %al // incl %eax
            .ascii "incl; # %eax"
            addl /* in the middle */ %eax, %ebx
            incl %ecx /* at the end */
            size = . - one
            """;
        IReadOnlyList<Statement> code = AssemblySyntax.Read(Text, s_preprocessed);

        Assert.Equal(["addl %eax, %ebx", "subl $';', %ebx", "movb $'\"', %al", "incl %ecx"], code.Where(s => s.Mnemonic.Length > 0).Select(s => s.Text));
        Assert.Equal(["one", "two"], code.First(s => s.Mnemonic.Length > 0).Labels);
        Assert.All(code, s => Assert.Equal(s.Text, Text[s.Start..s.End]));
    }

    [Fact]
    public void Follows_the_syntax_a_file_switches_to()
    {
        IReadOnlyList<Statement> code = AssemblySyntax.Read(".intel_syntax noprefix\nadd rax, 1\n.att_syntax\naddq $1, %rax", s_gnu);

        Assert.Equal([true, false], code.Where(s => s.Mnemonic.Length > 0).Select(s => s.Intel));
    }

    [Theory]
    [InlineData("section .text\nglobal add\nadd:\n ret", true, false)]
    [InlineData("%include \"x86inc.asm\"\n", true, false)]
    [InlineData(".text\n.globl add\nadd:\n ret", false, false)]
    [InlineData(".code\nadd2 PROC\n ret\nadd2 ENDP\nEND", false, true)]
    public void Tells_the_assemblers_apart(string text, bool nasm, bool masm) => Assert.Equal((nasm, masm), (AssemblySyntax.IsNasm(text), AssemblySyntax.IsMasm(text)));

    [Fact]
    public void Every_change_has_a_mutator()
    {
        Assert.Equal(26, AssemblyMutators.All.Count);
        Assert.All(AssemblyMutators.All, m => Assert.StartsWith("asm.", m.Id, StringComparison.Ordinal));
        Assert.True(AssemblyMutators.Matches("asm.*", "asm.add-to-sub"));
        Assert.False(AssemblyMutators.Matches("asm.add", "asm.add-to-sub"));
    }
}

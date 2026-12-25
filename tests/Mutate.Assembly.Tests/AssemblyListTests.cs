using System.Text;
using MutateNet.Core.Tests;

namespace MutateNet.Asm.Tests;

/// <summary>
/// Every instruction the mutators know, in each way it can be written, with what becomes of it; and how an assembly file is
/// read. The lists are in the Approved folder (see <see cref="Approved"/>).
/// </summary>
public sealed class AssemblyListTests
{
    private static readonly AssemblyTarget s_att = new(Processor.X64, ObjectFormat.Elf, Nasm: false, Preprocessed: false);
    private static readonly AssemblyTarget s_nasm = s_att with { Nasm = true };
    private static readonly AssemblyTarget s_arm = s_att with { Processor = Processor.Arm64 };

    private static readonly string[] s_conditions =
        ["e", "ne", "z", "nz", "l", "le", "g", "ge", "nge", "ng", "nle", "nl", "b", "be", "a", "ae", "nae", "na", "nbe", "nb", "c", "nc", "s", "ns", "o", "p"];

    private static readonly string[] s_flags =
    [
        "add", "sub", "cmp", "test", "and", "or", "xor", "adc", "sbb", "inc", "dec", "neg", "shl", "sal", "shr", "sar", "rol", "ror", "imul", "mul", "bt", "bts", "btr", "btc", "xadd", "cmpxchg",
        "comisd", "comiss", "ucomisd", "ucomiss", "vcomisd", "vcomiss", "vucomisd", "vucomiss", "ptest", "vptest", "bsf", "bsr", "tzcnt", "lzcnt", "popcnt",
    ];

    private static readonly string[] s_moves =
        ["mov", "movss", "movsd", "movaps", "movapd", "movups", "movupd", "movdqa", "movdqu", "movd", "movq", "movlps", "movhps", "movlpd", "movhpd", "movbe"];

    private static IEnumerable<string> Vectors()
    {
        foreach (string type in (string[])["ss", "sd", "ps", "pd"])
        {
            foreach (string name in (string[])["add", "sub", "mul", "div", "min", "max"])
            {
                yield return name + type;
            }
        }

        foreach (string name in (string[])["and", "or", "xor"])
        {
            yield return name + "ps";
            yield return name + "pd";
            yield return "p" + name;
        }

        foreach (string type in (string[])["b", "w", "d", "q", "sb", "sw", "usb", "usw"])
        {
            yield return "padd" + type;
            yield return "psub" + type;
        }

        foreach (string type in (string[])["sb", "sw", "sd", "ub", "uw", "ud"])
        {
            yield return "pmin" + type;
            yield return "pmax" + type;
        }

        foreach (string name in (string[])["psllw", "pslld", "psllq", "psrlw", "psrld", "psrlq", "psraw", "psrad", "sqrtsd", "pshufd"])
        {
            yield return name;
        }
    }

    private static IEnumerable<string> WideVectors()
    {
        foreach (string name in Vectors())
        {
            yield return "v" + name;
        }

        foreach (string name in (string[])["and", "or", "xor"])
        {
            yield return $"vp{name}d";
            yield return $"vp{name}q";
            yield return $"p{name}d";
        }

        foreach (string type in (string[])["ss", "sd", "ps", "pd"])
        {
            foreach (string order in (string[])["132", "213", "231"])
            {
                yield return $"vfmadd{order}{type}";
                yield return $"vfmsub{order}{type}";
            }
        }
    }

    /// <summary>One line for each text: the changes of its first instruction, or of its last one.</summary>
    private static void List(StringBuilder to, AssemblyTarget target, bool first, params IEnumerable<string> texts)
    {
        foreach (string text in texts)
        {
            IReadOnlyList<Statement> code = AssemblySyntax.Read(text, target);
            int at = Enumerable.Range(0, code.Count).Where(i => code[i].Mnemonic.Length > 0) is var all && first ? all.First() : all.Last();
            string changes = string.Join(" | ", AssemblyMutators.Find(code, at, target.Processor).Select(c => $"{c.MutatorId["asm.".Length..]}: {c.Text}"));
            to.Append(text.Replace("\n", " ; ", StringComparison.Ordinal)).Append("  =>  ").Append(changes.Length == 0 ? "-" : changes).Append('\n');
        }
    }

    [Fact]
    public void Mutators_of_x64_in_ATT_syntax()
    {
        var list = new StringBuilder();
        void Last(params IEnumerable<string> texts) => List(list, s_att, first: false, texts);
        void First(params IEnumerable<string> texts) => List(list, s_att, first: true, texts);

        list.Append("# conditions, after nothing that sets flags\n");
        Last(s_conditions.SelectMany(c => new[] { $"j{c} 1f", $"set{c} %al", $"cmov{c} %rsi, %rax", $"cmov{c}l %esi, %eax", $"cmov{c}q %rsi, %rax", $"cmov{c}w %si, %ax", $"cmov{c}b %sil, %al" }));
        Last("jmp 1f", "setx %al", "cmovxl %esi, %eax");
        list.Append("# conditions by what set the flags\n");
        Last(s_flags.SelectMany(f => new[] { $"{f} %eax, %ebx\njb 1f", $"{f} %eax, %ebx\nja 1f", $"{f} %eax, %ebx\njs 1f", $"{f} %eax, %ebx\njns 1f", $"{f} %eax, %ebx\njl 1f" }));
        Last(new[] { "nb", "nbe", "na", "nae", "be", "ae", "c" }.SelectMany(c => new[] { $"testq %rax, %rax\nj{c} 1f", $"cmpq %rax, %rax\nj{c} 1f" }));
        Last("cmpl %eax, %ebx\naddq $1, %rcx\njb 1f", "addq $1, %rcx\ncmpl %eax, %ebx\nnop\njb 1f", "cmpl %eax, %ebx\n1: jb 1f", "addq $1, %rcx\n1: jb 1f", "addq $1, %rcx\n1:\njb 1f");
        Last(string.Concat("addq $1, %rcx\n", string.Concat(Enumerable.Repeat("nop\n", 7)), "jb 1f"), string.Concat("addq $1, %rcx\n", string.Concat(Enumerable.Repeat("nop\n", 8)), "jb 1f"),
            string.Concat("addq $1, %rcx\n", string.Concat(Enumerable.Repeat(".p2align 4\n", 9)), "jb 1f"));

        list.Append("# arithmetic, with and without a size\n");
        string[] scalars = ["add", "sub", "adc", "sbb", "and", "or", "xor", "shl", "sal", "shr", "sar", "rol", "ror", "cmp", "test", "bt"];
        Last(scalars.SelectMany(n => new[]
        {
            $"{n} %rsi, %rax", $"{n}b %sil, %al", $"{n}w %si, %ax", $"{n}l %esi, %eax", $"{n}q %rsi, %rax", $"{n}x %rsi, %rax", $"{n}l %eax, %eax", $"{n}l %r8d, %r8d", $"{n}w %ax, %ax",
            $"{n}q $8, %rsp", $"{n}l $8, (%rdi)", $"{n}q %rsi, %rsp",
        }));
        Last("inc %eax", "incl %eax", "incq (%rdi)", "decb %al", "decw %ax", "dec %rax", "incq %rsp", "shlx %rcx, %rsi, %rax", "shrx %rcx, %rsi, %rax", "sarx %rcx, %rsi, %rax", "shlxq %rcx, %rsi, %rax", "add", "incl");
        Last("negl %eax", "neg %rax", "negq %rsp", "negb %spl", "notq %rax", "not %eax", "neg", "not %rsp", "negl %eax, %ebx");
        Last("mull %ecx", "mulq %rcx", "divl %ecx", "divq %rcx", "div %rcx", "idivl %ecx", "idivq (%rdi)", "idiv %rcx", "divb %cl", "div %rcx, %rax");
        Last("imul %rcx", "imull %ecx", "imull %ecx, %eax", "imulq (%rdi), %rax", "imul %rcx, %rax", "imulq $5, %rax", "imulq $5, %rcx, %rax", "imulq $five, %rcx, %rax", "imulq $0x1F, %rcx, %rax", "imulw $5, %cx, %ax", "imulq $5, %rcx, %rax, %rbx");
        list.Append("# lea\n");
        Last("lea (%rdi), %rax", "leaq (%rdi,%rsi,4), %rax", "leal 4(%rdi), %eax", "leaq 0x10(%rdi,%rsi), %rax", "leaq -1(%rdi), %rax", "leaq table(%rip), %rax", "leaq (%rsp), %rax", "leaq 8(%rbp), %rax", "leaq (%rdi,%rbp), %rax", "leaq 8(%esp), %rax",
            "leaq 8(%rdi), %rsp", "leaq 8(%rdi), %rbp", "leaq table, %rax", "leaq 010(%rdi), %rax", "leaq 8(%rip), %rax", "leaw 4(%rdi), %ax", "leaq (%rdi)", "leaq 8(%RSP), %rax");
        list.Append("# extensions\n");
        Last("movsbw %al, %ax", "movsbl %al, %eax", "movsbq %al, %rax", "movswl %ax, %eax", "movswq %ax, %rax", "movzbw %al, %ax", "movzbl %al, %eax", "movzbq %al, %rax", "movzwl %ax, %eax", "movzwq %ax, %rax", "movzbl %al", "movsx %al, %eax", "movzx %al, %eax");
        Last("movslq %eax, %rbx", "movslq %eax, %rsi", "movslq %eax, %r10", "movslq %eax, %ebx", "movslq %eax", "movsxd %eax, %rbx", "cltq", "cqto", "cltd", "cdqe", "cqo", "cdq", "movslq %eax, %R10", "movslq %eax, a");
        list.Append("# moves and stores\n");
        Last(s_moves.SelectMany(n => new[] { $"{n} %xmm0, (%rdi)", $"v{n} %xmm0, 8(%rdi)", $"{n} (%rdi), %xmm0", $"{n} %xmm0, %xmm1", $"{n} %xmm0, 8(%rsp)", $"{n} %xmm0, counter", $"{n} %xmm0, counter(%rip)" }));
        Last("movb %al, (%rdi)", "movw %ax, (%rdi)", "movl %eax, (%rdi)", "movl %eax, -4(%rbp)", "movl %eax, (%ebp)", "movl %eax, %fs:0", "movabsq %rax, 0x1234", "movabs %rax, counter", "movntdq %xmm0, (%rdi)", "vextractf128 $1, %ymm0, (%rdi)", "movl %eax, %cr0",
            "vmovaps %ymm0, %ymm1", "vmovaps %zmm0, %zmm1", "movq %mm0, %mm1", "movd %xmm0, %k1", "movl %eax", "vmovq %xmm0, (%rdi)", "mov %eax, %st", "movups %XMM0, %XMM1");
        list.Append("# numbers\n");
        Last(new[] { "%rax", "%eax", "%ax", "%al", "%ah", "%rbx", "%ebx", "%bl", "%sil", "%dil", "%rsi", "%r8", "%r8d", "%r8w", "%r8b", "%r15", "%rsp", "%esp", "%rbp", "(%rdi)", "8(%rsp)", "%xmm0" }.SelectMany(r => new[] { $"mov $1, {r}", $"movq $1, {r}", $"movl $0, {r}" }));
        Last("movb $1, %al", "movw $1, %ax", "movabsq $5, %rax", "movabs $5, %rax", "movl $0x0f, %eax", "movl $0XfF, %eax", "movl $-0x1, %eax", "movl $00, %eax", "movl $0, %eax", "movl $-01, %eax", "movl $-5, %eax", "movl $9223372036854775807, %eax",
            "movabsq $0xffffffffffffffff, %rax", "movabsq $0xfffffffffffffffe, %rax", "movl $0x, %eax", "movl $five, %eax", "movl $5+1, %eax", "movl 5, %eax", "movl $+5, %eax", "movl $ 5, %eax");
        First(
            "movl $1, %ebx\nmovb $2, %bl", "movl $1, %ebx\nmovw $2, %bx", "movl $1, %ebx\nmovl $2, %ebx", "movl $1, %ebx\nsete %bh", "movl $1, %ebx\nmovb $2, %cl", "movl $1, %r8d\nmovb $2, %r8b", "movl $1, %r8d\nmovw $2, %r8w", "movl $1, %esi\nmovb $2, %sil",
            "movl $1, %ebx\ncall f", "movl $1, %eax\ncallq f", "movl $1, %eax\nret\ncall f", "movl $1, %eax\nretq\ncall f", "movl $1, %eax\njmp 1f\ncall f", "movl $1, %eax\nb 1f\ncall f", "movl $1, %eax\nbr %rax\ncall f", "movl $1, %eax\nje 1f\ncall f", "movl $1, %eax\n1: call f",
            "movl $1, %eax\n.p2align 4\ncall f",
            "movl $1, %eax\n" + string.Concat(Enumerable.Repeat("nop\n", 7)) + "call f", "movl $1, %eax\n" + string.Concat(Enumerable.Repeat("nop\n", 8)) + "call f", "movl $1, %eax\n" + string.Concat(Enumerable.Repeat(".p2align 4\n", 9)) + "call f",
            "movl $1, %eax\n1: syscall", "movl $1, %eax\nsysenter", "movl $1, %eax\nint $0x80", "movl $1, %eax\nretq\nsyscall", "movl $1, %eax\nret\nsyscall", "movl $1, %ebx\nsyscall", "movl $1, %eax\nnop",
            "xorl %eax, %eax\nmovb $1, %al", "xorl %eax, %eax\nsyscall", "xorl %ebx, %ebx\nmovb $1, %bl");
        Last("xorq %rbx, %rbx", "subl %ebx, %ebx", "xorw %bx, %bx", "xorb %bl, %bl", "xorl %EBX, %ebx", "sbbl %ebx, %ebx", "xorl %ebx, %ecx", "xorq %r9, %r9", "xorl %r9d, %r9d", "xorw %r9w, %r9w", "xorb %r9b, %r9b", "xorl (%rdi), (%rdi)");
        list.Append("# calls\n");
        Last("call f", "callq f", "call *%rax", "call *(%rax)", "call exit", "call _exit", "call _Exit", "call __assert_fail", "call __stack_chk_fail", "call __cxa_throw", "call _Unwind_Resume", "call ExitProcess", "call quick_exit", "call longjmp", "call abort@PLT", "call exits",
            "call __tls_get_addr", "call f, g", "call", "callw f", "syscall");
        First("call next\nnext: popq %rax", "call 1f\n1: popq %rax", "call next\nother: popq %rax", "call next\nnop\nnext: popq %rax", "call other\nother: next: popq %rax");
        list.Append("# prefixes, positions and names for the linker\n");
        Last("lock incl (%rdi)", "lock xaddl %eax, (%rdi)", "rep movsb", "notrack jmp *%rax", "bnd je 1f", "xacquire lock addl $1, (%rdi)", "data16 addl $1, %eax", "repne scasb", "LOCK ADDL $1, (%RDI)");
        Last(new[] { "lock", "rep", "repe", "repz", "repne", "repnz", "notrack", "bnd", "data16", "xacquire", "xrelease", "nop" }.Select(p => $"{p}\naddl $1, (%rdi)"));
        Last("addq counter@tpoff(%rip), %rax", "callq f@PLT", "movl $., %eax", "jne .", "jne .+4", "jne .-4", "jne .L4", "jne 1f", "addl $1, a.b(%rip)", "movl $(.-a), %eax", "addl $8, (.)");
        list.Append("# vectors\n");
        Last(Vectors().Select(n => $"{n} %xmm1, %xmm2"));
        Last(WideVectors().Select(n => $"{n} %ymm1, %ymm2, %ymm3"));
        Last("xorps %xmm1, %xmm1", "vxorps %xmm1, %xmm1, %xmm2", "vxorps %xmm1, %xmm2, %xmm2", "vxorps %xmm1, %xmm2, %xmm1", "psubd %xmm1, %xmm1", "vpsubd %xmm1, %xmm1, %xmm2", "andps %xmm1, %xmm1", "orps %xmm1, %xmm1", "pand %xmm1, %xmm1", "por %xmm1, %xmm1", "subsd %xmm1, %xmm1",
            "addsd %xmm1, %xmm1", "vpand %xmm1, %xmm1, %xmm2", "paddd (%rdi), %xmm1");

        Approved.Matches("x64-att.txt", list.ToString());
    }

    [Fact]
    public void Mutators_of_x64_in_Intel_syntax()
    {
        var list = new StringBuilder();
        void Last(params IEnumerable<string> texts) => List(list, s_nasm, first: false, texts);

        Last(s_conditions.SelectMany(c => new[] { $"j{c} short .next", $"set{c} al", $"cmov{c} rax, rsi", $"cmov{c}l eax, esi" }));
        Last("cmp eax, ebx\njb .next", "add eax, ebx\njb .next", "addl eax, ebx\njb .next", "test eax, eax\njs .next");
        Last(new[] { "add", "sub", "adc", "sbb", "and", "or", "xor", "shl", "sal", "shr", "sar", "rol", "ror", "cmp" }.SelectMany(n => new[] { $"{n} rax, rsi", $"{n} eax, eax", $"{n} rsp, 8", $"{n} dword [rdi], 8", $"{n}q rax, rsi", $"{n} spl, 1" }));
        Last("inc eax", "dec qword [rdi]", "inc rsp", "neg eax", "not rax", "neg rsp", "mul rcx", "div ecx", "idiv qword [rdi]", "imul rcx", "imul rax, rcx", "imul rax, [rdi]", "imul rax, 5", "imul rax, -5", "imul rax, rcx, 5", "imul rax, rcx, FIVE", "imul rax, r9", "imul rax, 0x1f", "imul rax, -r9", "imul rax,");
        Last("lea rax, [rdi]", "lea rax, [rdi+rsi*4]", "lea rax, [ rdi + 8 ]", "lea eax, [edi+4]", "lea rax, [r8d+0x10]", "lea rax, [rsp+8]", "lea rax, [rbp]", "lea rax, [rip+8]", "lea rax, [table+rdi]", "lea rsp, [rdi+8]", "lea rbp, [rdi+8]", "lea rax, qword [rdi]", "lea rax, [rdi", "LEA RAX, [RDI]", "lea rax, table", "lea ax, [rdi]");
        Last("movsx eax, al", "movzx eax, al", "movsxd rax, ebx", "movsxd rsi, [rdi]", "movsxd r10, eax", "movsxd eax, ebx", "movsxd rax", "movsxd RAX, ebx", "cdqe", "cqo", "cdq", "cltq", "movsx eax", "movslq rax, ebx");
        Last(s_moves.SelectMany(n => new[] { $"{n} [rdi], xmm0", $"{n} xmm0, [rdi]", $"{n} [rsp+8], xmm0", $"v{n} [rdi], ymm0", $"{n} rax, 5" }));
        Last(new[] { "rax", "eax", "ax", "al", "ah", "ebx", "sil", "bpl", "spl", "r8", "r8d", "r8w", "r8b", "r16", "rsp", "[rdi]", "dword [rdi]", "[rsp]" }.SelectMany(r => new[] { $"mov {r}, 1", $"xor {r}, {r}" }));
        Last("mov rax, 5h", "mov rax, $5", "mov rax, five", "mov rax, 010", "mov RAX, 0x0F", "mov rax, 5 ; comment");
        Last("call f", "call rax", "call [rax]", "call exit", "call exit wrt ..plt", "jne $", "jne $+5", "jne $$", "jne .", "mov rax, $-start", "add rax, a.b", "lock add dword [rdi], 1", "rep movsb", "rep stosq");
        Last(Vectors().Select(n => $"{n} xmm1, xmm2"));
        Last(WideVectors().Select(n => $"{n} ymm1, ymm2, ymm3"));
        Last("pxor xmm1, xmm1", "vpxor xmm0, xmm1, xmm1", "vpxor xmm1, xmm1, xmm2", "vpxor xmm0, xmm1, xmm2");

        Approved.Matches("x64-intel.txt", list.ToString());
    }

    [Fact]
    public void Mutators_of_Arm64()
    {
        var list = new StringBuilder();
        void Last(params IEnumerable<string> texts) => List(list, s_arm, first: false, texts);
        void First(params IEnumerable<string> texts) => List(list, s_arm, first: true, texts);

        string[] conditions = ["eq", "ne", "mi", "pl", "lt", "le", "gt", "ge", "lo", "ls", "hi", "hs", "cc", "cs", "vs", "al"];
        Last(conditions.SelectMany(c => new[] { $"b.{c} 1f", $"b{c} 1f", $"cset w0, {c}", $"csetm w0, {c}", $"csel w0, w1, w2, {c}", $"fcsel d0, d1, d2, {c}", $"cset w0, {c.ToUpperInvariant()}" }));
        Last(new[] { "cset", "csetm", "csel", "csinc", "csinv", "csneg", "cinc", "cinv", "cneg", "fcsel" }.SelectMany(n => new[] { $"{n} w0, w1, w2, lt", $"{n} w0, x", $"{n} lt" }));
        Last(new[] { "cmp", "cmn", "ccmp", "ccmn", "fcmp", "fcmpe", "fccmp", "tst", "ands", "bics", "adds", "subs", "adcs", "sbcs", "negs", "ngcs", "add" }.SelectMany(f => new[] { "lo", "ls", "hi", "hs", "cc", "cs", "lt" }.Select(c => $"{f} x0, x1\nb.{c} 1f")));
        string[] three =
        [
            "add", "sub", "adds", "subs", "adc", "sbc", "adcs", "sbcs", "madd", "msub", "mla", "mls", "mul", "sdiv", "udiv", "fadd", "fsub", "fmadd", "fmsub", "fmla", "fmls", "fmul", "fdiv", "fmin", "fmax", "fminnm", "fmaxnm", "smin", "smax", "umin", "umax",
            "and", "orr", "eor", "lsl", "lsr", "asr", "ushr", "shl", "sshr", "cbz", "cbnz", "tbz", "tbnz", "ldrb", "ldrh", "ldurb", "ldurh", "uxtb", "uxth", "ldrsb", "ldrsh", "ldrsw", "ldursb", "ldursh", "ldursw", "sxtb", "sxth", "sxtw", "bic", "ldr",
        ];
        Last(three.SelectMany(n => new[] { $"{n} x0, x1, x2", $"{n} w0, w1, w1", $"{n} x0, xzr, x2", $"{n} w0, w1, WZR", $"{n} sp, x1, x2", $"{n} x0, x29, x2", $"{n} x0", $"{n} x0, x1", $"{n} v0.4s, v1.4s, v2.s[1]", $"{n} x0, x1, :lo12:a", $"{n} X0, [X1]" }));
        Last("add x0, wsp, #1", "add x0, fp, #1", "add x0, x1, sp", "neg x0, x1", "mvn w0, w1", "neg v0.4s, v1.4s", "mvn v0.16b, v1.16b", "fneg d0, d1", "fneg v0.2d, v1.2d", "neg x0", "fneg d0", "neg x0, x1, lsl #1");
        Last("bl f", "blr x8", "bl exit", "bl _exit", "bl _Exit", "bl __assert_fail", "bl __stack_chk_fail", "bl __cxa_throw", "bl _Unwind_Resume", "bl longjmp", "bl quick_exit", "bl abort", "bl aborted", "bl", "br x8", "b 1f");
        Last("mov x0, #1", "mov x0, 1", "movz x0, #0x1F", "movz x0, #1, lsl #16", "mov x0, x1", "mov x0, #-0x1", "mov sp, #1", "mov x29, #1", "mov x0, #one", "mov x0, #9223372036854775807", "mov w8, #1", "mov x16, #1", "movk x0, #1", "mov x0, #01");
        First("mov x8, #1\nsvc #0", "mov w8, #1\nsvc #0", "mov x16, #1\nsvc #0x80", "mov x18, #1\nsvc #0", "mov x0, #1\nsvc #0", "mov x8, #1\nnop\n1: svc #0", "mov x8, #1\nret\nsvc #0", "mov x8, #1\nnop", "mov x80, #1\nsvc #0");
        Last(new[] { "str", "strb", "strh", "stur", "sturb", "sturh", "stp", "stlr" }.SelectMany(n => new[] { $"{n} x0, [x1]", $"{n} x0, [x1, #8]", $"{n} x0, [sp, #8]", $"{n} x0, [x29, #-8]", $"{n} x0, [x1, #8]!", $"{n} x0, [x1], #8", $"{n} x0", $"{n} x0, x2, [x1]", $"{n} x0, [x1, :lo12:a]" }));

        Approved.Matches("arm64.txt", list.ToString());
    }

    [Fact]
    public void Mutators_with_their_groups_and_descriptions() =>
        Approved.Matches("mutators.txt", string.Concat(AssemblyMutators.All.Select(m => $"{m.Id} | {m.Group} | {m.Description}\n")));

    private static readonly string[] s_files =
    [
        "a: b: \"c d\": $e: 1: addl %eax, %ebx",
        "a :addl %eax, %ebx\na::b\n.a:\n",
        "  addl  %eax ,%ebx  \n\taddl\t%eax,\t%ebx\r\nnop\r\n",
        "addl %eax, %ebx;subl %eax, %ebx ; nop",
        "addl %eax, %ebx # comment\nnop // comment\nret ; nop\n# whole line\n  # indented\n// whole\n",
        "addl %eax, %ebx /* a */\n/* b */ nop\nmov /* c */ %eax, %ebx\n/* d\n e */ ret\nnop /* f\n g */\nnop /* never closed",
        "#define X \\\n nop\n#if A\\\r\n nop\nret\n#endif",
        ".ascii \"a;b # c // d /* e\"\nnop\n.ascii \"a\\\"; nop\"\nnop\n.ascii \"open\nnop\n.ascii \"a\\",
        "movb $'a', %al\nmovb $'\\n', %al\nmovb $';, %al\nmovb $'#', %al\nmovb $'\nnop\nmovb $'\\",
        ".macro m\nnop\n.endm\nnop\n.rept 2\n.irp a,b\nnop\n.endr\nnop\n.endr\nnop\n.irpc a,b\nnop\n.endr\n.rep 2\nnop\n.endr\nnop\n.endm\nnop\n.macro m\nnop\n.endmacro\nnop",
        ".intel_syntax noprefix\nadd eax, 1\n.att_syntax\nadd $1, %eax\n.macro m\n.intel_syntax noprefix\n.endm\nadd $1, %eax",
        "nop\n.code32\nnop\n.code64\nnop\n.code16\nnop\n.code64\nnop\n.code16gcc\nnop\n.code64\nnop",
        "a = 5\na=5\na equ 5\na EQU 5\nequal 5\n.set a, 5\n5: nop\n*nop\n%nop",
        "lock incl (%rdi)\nLOCK  incl (%rdi)\nrep; movsb\nlock\nxacquire lock incl (%rdi)\nnotrack jmp *%rax\nbnd ret\nrepz ret\nrepne scasb\nrepnz scasb\nrepe cmpsb\ndata16 nop\nxrelease nop\nlocked nop",
        "leaq 8(%rdi,%rsi,2), %rax\nvaddps {rn-sae}, %zmm1, %zmm2\nmov a[1,2], b\nadd ,\nadd a,\nadd )a,b(,c",
        "section .text\nadd rax, 1 ; nop\nmov al, ';'\nmov al, \"'\"\nmov al, `\\`;`\nmov al, '\\'\n[section .data]\ndb 1\nsegment .a\n[segment b]\nnop\n%macro m 0\n[section c]\nnop\n%endmacro\nnop\nsection .text\nnop",
        "bits 64\nnop\nbits 32\nnop\n[bits 64]\nnop\n[bits 16]\nnop\nuse64\nnop\nuse32\nnop\nuse64\nnop\nuse16\nnop\nBITS 64\nnop",
        "%macro a 0\nnop\n%endmacro\n%imacro a 0\nnop\n%endm\n%rmacro a 0\nnop\n%endmacro\n%irmacro a 0\nnop\n%endmacro\n%rep 2\nnop\n%endrep\nnop\n%endrep\nnop",
        "add rax, \\\n 1\nadd rax, \\ \t\r\n 1\nadd rax, \\x\nnop\nnop \\",
        ".next: nop\na@b: nop\na?b~c#d: nop\n..@x: nop\na:: nop",
        "",
        "\n\n  \n",
        "global f\nextern f\nstatic f\ncommon f 4\nrequired f\ndefault rel\ncpu x64\norg 0\nabsolute 0\nalign 4\nalignb 4\ntimes 4 nop\ndb 1\ndw 1\ndd 1\ndq 1\ndt 1\ndo 1\ndy 1\ndz 1\nresb 1\nresw 1\nresd 1\nresq 1\nrest 1\nreso 1\nresy 1\nresz 1\nequ 1\nincbin \"a\"\nstruc a\nendstruc\nistruc a\nat b\niend\nnop",
    ];

    [Fact]
    public void Statements_as_they_are_read()
    {
        (string Name, AssemblyTarget Target)[] targets =
        [
            ("gnu", s_att), ("gnu .S", s_att with { Preprocessed = true }), ("nasm", s_nasm), ("arm", s_arm), ("arm macOS", s_arm with { Format = ObjectFormat.MachO, Preprocessed = true }),
        ];
        var list = new StringBuilder();
        foreach (string file in s_files)
        {
            list.Append("=== ").Append(Show(file)).Append('\n');
            foreach (IGrouping<string, string> same in targets.GroupBy(t => string.Concat(AssemblySyntax.Read(file, t.Target).Select(Describe)), t => t.Name))
            {
                list.Append("--- ").AppendJoin(", ", same).Append('\n').Append(same.Key);
            }
        }

        Approved.Matches("statements.txt", list.ToString());

        static string Show(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal);

        static string Describe(Statement s) =>
            $"{s.Start}-{s.End} [{Show(s.Text)}]{string.Concat(s.Labels.Select(l => $" label={l}"))}{(s.Mnemonic.Length > 0 ? $" {(s.Prefix.Length > 0 ? $"prefix=[{s.Prefix}] " : "")}<{s.Mnemonic}>({string.Join('|', s.Operands)})" : "")}"
            + $"{(s.Intel ? " intel" : "")}{(s.Open ? " open" : "")}{(s.Section.Length > 0 ? $" in {s.Section}" : "")}\n";
    }

    [Theory]
    [InlineData("section .text", true, false)]
    [InlineData(" [SECTION .text]", true, false)]
    [InlineData("nop\nsegment .text", true, false)]
    [InlineData("bits 64", true, false)]
    [InlineData("global f", true, false)]
    [InlineData("extern f", true, false)]
    [InlineData("default rel", true, false)]
    [InlineData("%define A 1", true, false)]
    [InlineData("%macro a 0", true, false)]
    [InlineData("%if A", true, false)]
    [InlineData("global f\n.global f", false, false)]
    [InlineData("nop", false, false)]
    [InlineData(".model flat", false, true)]
    [InlineData(".CONST", false, true)]
    [InlineData("add2 endp", false, true)]
    [InlineData("_TEXT segment", false, true)]
    [InlineData("includelib a.lib", false, true)]
    [InlineData(".code\n.text", false, false)]
    public void One_line_can_tell_the_assembler(string text, bool nasm, bool masm) => Assert.Equal((nasm, masm), (AssemblySyntax.IsNasm(text), AssemblySyntax.IsMasm(text)));
}

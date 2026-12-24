using System.Globalization;
using System.Text;
using MutateNet.Tree;

namespace MutateNet.Assembly;

/// <summary>A mutant of a file, before it has a place in a run.</summary>
/// <param name="Statement">The index of its statement.</param>
/// <param name="Change">What it does.</param>
internal sealed record AssemblyMutation(int Statement, Change Change);

/// <summary>An instrumented file.</summary>
internal sealed record PlacedFile(string Text, IReadOnlyList<PlacedMutant> Placed);

/// <summary>
/// Writes mutants into an assembly file. In front of an instruction with mutants comes a jump through a variable, which
/// changes no register, no flag and not the stack. The variable first leads to code that saves everything the processor
/// holds, asks mutate_net_asm_pick (C, in the switch) where to go, puts everything back and goes there. Without coverage
/// or a hit limit the switch then stores the answer in the variable, so from then on only the jump is left.
/// </summary>
internal sealed class AssemblyPlacer
{
    // Leaves the red zone alone: 128 bytes below the stack pointer that a function may use without asking.
    private const string RedZone = "128";

    private readonly StringBuilder _out = new();
    private readonly AssemblyTarget _target;
    private readonly List<PlacedMutant> _placed = [];
    private readonly string _label;
    private int _bytes;
    private int _counted;
    private int _skips;

    private AssemblyPlacer(AssemblyTarget target)
    {
        _target = target;
        // Local names: they are in no symbol table, and in NASM they do not end the scope of labels such as .loop.
        _label = (target.Nasm ? "..@" : target.Format == ObjectFormat.MachO ? "L" : ".L") + "mutate_net_";
    }

    /// <summary>What a site with these mutants leaves in the object file, so that one can see which were assembled.</summary>
    public static string Mark(IEnumerable<int> ids) => $"mutate.net:asm:{string.Join(',', ids)};";

    /// <summary>Places the mutants of a file.</summary>
    /// <param name="text">The file.</param>
    /// <param name="code">Its statements.</param>
    /// <param name="mutants">The mutants with their ids, in the order of the statements.</param>
    /// <param name="target">What the file is for.</param>
    public static PlacedFile Place(string text, IReadOnlyList<Statement> code, IReadOnlyList<(int Id, AssemblyMutation Mutation)> mutants, AssemblyTarget target)
    {
        if (mutants.Count == 0)
        {
            return new PlacedFile(text, []);
        }

        var placer = new AssemblyPlacer(target);
        ILookup<int, (int Id, AssemblyMutation Mutation)> sites = mutants.ToLookup(m => m.Mutation.Statement);
        int copied = 0;
        int end = text.Length;
        int site = 0;
        (int Start, int First) member = (0, 0);
        for (int i = 0; i < code.Count; i++)
        {
            Statement s = code[i];
            if (s.Text is ".end")
            {
                end = s.Start; // the assembler reads no further
                break;
            }

            if (s.Labels.Any(l => IsFunction(l, target)))
            {
                placer._out.Append(text, copied, s.Start - copied);
                copied = s.Start;
                placer.CloseMember(member);
                member = (placer.Position(), placer._placed.Count);
            }

            if (sites.Contains(i))
            {
                placer._out.Append(text, copied, s.Start - copied);
                placer.WriteSite(s, [.. sites[i]], ++site);
                copied = s.End;
            }
            else if (s.Mnemonic.Length > 0 && placer.Far(s) is { } far)
            {
                placer._out.Append(text, copied, s.Start - copied).Append('\n').Append(far);
                copied = s.End;
            }
        }

        placer._out.Append(text, copied, end - copied);
        placer.CloseMember(member);
        placer.WriteEntry();
        placer._out.Append(text, end, text.Length - end);
        return new PlacedFile(placer._out.ToString(), placer._placed);
    }

    /// <summary>Whether a label starts a function: not one for a jump inside of it.</summary>
    public static bool IsFunction(string label, AssemblyTarget target) =>
        !label.StartsWith('.') && !char.IsAsciiDigit(label[0]) && (target.Format != ObjectFormat.MachO || !label.StartsWith('L'));

    private int Position()
    {
        // The compiler and the blame count bytes.
        string added = _out.ToString(_counted, _out.Length - _counted);
        _bytes += Encoding.UTF8.GetByteCount(added);
        _counted = _out.Length;
        return _bytes;
    }

    private void CloseMember((int Start, int First) member)
    {
        int end = Position();
        for (int i = member.First; i < _placed.Count; i++)
        {
            _placed[i] = _placed[i] with { Member = member.Start..end };
        }
    }

    private void WriteSite(Statement s, (int Id, AssemblyMutation Mutation)[] mutants, int site)
    {
        string n = site.ToString(CultureInfo.InvariantCulture);
        string back = $"{_label}end_{n}";
        _out.Append('\n');
        int start = Position();
        int first = _placed.Count;
        bool arm = _target.Processor == Processor.Arm64;
        if (_target.Nasm)
        {
            WriteNasmSwitch(s, mutants, n);
        }
        else if (arm)
        {
            WriteArmSwitch(mutants, n);
        }
        else
        {
            WriteGnuSwitch(s, mutants, n);
        }

        // Arm64's stub needs two registers; whatever comes next gives them back first.
        string restore = arm ? "\thint #38\n\tldp x16, x17, [sp], #144\n" : "";
        foreach ((int id, AssemblyMutation mutation) in mutants)
        {
            _out.Append(CultureInfo.InvariantCulture, $"{_label}{n}_{id}:\n{restore}");
            int from = Position();
            Statement changed = s with { Text = mutation.Change.Text, Mnemonic = FirstWord(mutation.Change.Text, s.Prefix) };
            _out.Append(Far(changed) ?? changed.Text);
            int to = Position();
            _placed.Add(new PlacedMutant(id, from..to, default, default));
            _out.Append(CultureInfo.InvariantCulture, $"\n\t{(arm ? "b" : "jmp")} {back}\n");
        }

        _out.Append(CultureInfo.InvariantCulture, $"{_label}original_{n}:\n{restore}{Far(s) ?? s.Text}\n{back}:"); // the line goes on: with a comment, or another statement
        int end = Position();
        for (int i = first; i < _placed.Count; i++)
        {
            _placed[i] = _placed[i] with { Site = start..end };
        }
    }

    private static string FirstWord(string text, string prefix)
    {
        string rest = text.StartsWith(prefix, StringComparison.Ordinal) ? text[prefix.Length..] : text;
        int end = rest.IndexOfAny([' ', '\t']);
        return (end < 0 ? rest : rest[..end]).ToLowerInvariant();
    }

    private void WriteGnuSwitch(Statement s, (int Id, AssemblyMutation Mutation)[] mutants, string n)
    {
        (string open, string close) = s.Intel ? ("\t.att_syntax prefix\n", "\t.intel_syntax noprefix\n") : ("", "");
        _out.Append($"""
            {open}	jmp *{_label}slot_{n}(%rip)
            {_label}ask_{n}:
            	leaq -136(%rsp), %rsp
            	pushq %rax
            	leaq {_label}site_{n}(%rip), %rax
            	jmp {_label}enter
            {close}
            """.ReplaceLineEndings("\n"));
        WriteGnuTable(mutants, n);
    }

    private void WriteArmSwitch((int Id, AssemblyMutation Mutation)[] mutants, string n)
    {
        _out.Append($"""
            	stp x16, x17, [sp, #-144]!
            	{ArmAddress("x16", $"{_label}slot_{n}", load: true)}
            	br x16
            {_label}ask_{n}:
            	hint #38
            	{ArmAddress("x16", $"{_label}site_{n}", load: false)}
            	b {_label}enter

            """.ReplaceLineEndings("\n"));
        WriteGnuTable(mutants, n);
    }

    private string ArmAddress(string register, string symbol, bool load)
    {
        bool apple = _target.Format == ObjectFormat.MachO;
        string page = apple ? $"{symbol}@PAGE" : symbol;
        string rest = apple ? $"{symbol}@PAGEOFF" : $":lo12:{symbol}";
        return $"adrp {register}, {page}\n\t" + (load ? $"ldr {register}, [{register}, {rest}]" : $"add {register}, {register}, {rest}");
    }

    private void WriteGnuTable((int Id, AssemblyMutation Mutation)[] mutants, string n)
    {
        string section = _target.Format == ObjectFormat.MachO ? "__DATA,__data" : ".data.mutate_net,\"aw\"";
        _out.Append(CultureInfo.InvariantCulture, $"\t.pushsection {section}\n\t.balign 8\n{_label}slot_{n}:\n\t.quad {_label}ask_{n}\n{_label}site_{n}:\n\t.quad {_label}slot_{n}, {_label}original_{n}, {mutants.Length}\n");
        foreach ((int id, _) in mutants)
        {
            _out.Append(CultureInfo.InvariantCulture, $"\t.quad {id}, {_label}{n}_{id}\n");
        }

        _out.Append(CultureInfo.InvariantCulture, $"\t.ascii \"{Mark(mutants.Select(m => m.Id))}\"\n\t.popsection\n");
    }

    private void WriteNasmSwitch(Statement s, (int Id, AssemblyMutation Mutation)[] mutants, string n)
    {
        _out.Append($"""
            	jmp qword [rel {_label}slot_{n}]
            {_label}ask_{n}:
            	lea rsp, [rsp-136]
            	push rax
            	lea rax, [rel {_label}site_{n}]
            	jmp {_label}enter
            [section .data]
            	align 8, db 0
            {_label}slot_{n}: dq {_label}ask_{n}
            {_label}site_{n}: dq {_label}slot_{n}, {_label}original_{n}, {mutants.Length}

            """.ReplaceLineEndings("\n"));
        foreach ((int id, _) in mutants)
        {
            _out.Append(CultureInfo.InvariantCulture, $"\tdq {id}, {_label}{n}_{id}\n");
        }

        _out.Append(CultureInfo.InvariantCulture, $"\tdb \"{Mark(mutants.Select(m => m.Id))}\"\n{(s.Section.Length > 0 ? s.Section : "__SECT__")}\n");
    }

    /// <summary>
    /// A jump that reaches further. The code between it and its target has grown, and some jumps have room for one byte
    /// of distance only. Null for an instruction that needs no change.
    /// </summary>
    private string? Far(Statement s)
    {
        if (_target.Processor == Processor.Arm64)
        {
            if (s.Mnemonic is not ("tbz" or "tbnz") || s.Operands.Count != 3)
            {
                return null;
            }

            string over = $"{_label}over_{++_skips}";
            return $"\t{(s.Mnemonic == "tbz" ? "tbnz" : "tbz")} {s.Operands[0]}, {s.Operands[1]}, {over}\n\tb {s.Operands[2]}\n{over}:";
        }

        if (s.Mnemonic is "loop" or "loope" or "loopz" or "loopne" or "loopnz" or "jrcxz" or "jecxz" && s.Operands.Count == 1)
        {
            string taken = $"{_label}over_{++_skips}";
            return $"\t{s.Prefix}{s.Mnemonic} {taken}a\n\tjmp {taken}b\n{taken}a:\n\tjmp {WithoutShort(s.Operands[0])}\n{taken}b:";
        }

        return s.Mnemonic.StartsWith('j') && s.Operands.Count == 1 && WithoutShort(s.Operands[0]) is var target && target != s.Operands[0]
            ? $"\t{s.Prefix}{s.Mnemonic} {target}"
            : null;

        static string WithoutShort(string operand) => operand.StartsWith("short ", StringComparison.OrdinalIgnoreCase) ? operand[6..].TrimStart() : operand;
    }

    /// <summary>The code all sites of a file share: saves the processor's state around the call of the switch.</summary>
    private void WriteEntry()
    {
        string pick = (_target.Format == ObjectFormat.MachO ? "_" : "") + "mutate_net_asm_pick";
        bool windows = _target.Format == ObjectFormat.Coff;
        string text = _target switch
        {
            { Processor: Processor.Arm64 } => ArmEntry(pick),
            { Nasm: true } => NasmEntry(pick, windows),
            _ => GnuEntry(pick),
        };
        _out.Append('\n').Append(text.ReplaceLineEndings("\n"));
    }

    // On entry rax holds the site; the stack holds the old rax, room for the answer, and the red zone. 2752 bytes are
    // enough for xsave up to AVX-512; the flag says whether the processor has it (1), or only fxsave (2).
    private string NasmEntry(string pick, bool windows) => $"""
        [section .data]
        	align 4, db 0
        {_label}saves: dd 0
        extern {pick}
        [section .text]
        {_label}enter:
        	pushfq
        	cld
        	push rcx
        	push rdx
        	push rbx
        	push rsi
        	push rdi
        	push rbp
        	push r8
        	push r9
        	push r10
        	push r11
        	push r12
        	mov rbp, rax
        	mov r12d, [rel {_label}saves]
        	test r12d, r12d
        	jnz {_label}known
        	mov eax, 1
        	xor ecx, ecx
        	cpuid
        	mov r12d, 2
        	bt ecx, 27
        	jnc {_label}found
        	mov r12d, 1
        {_label}found:
        	mov [rel {_label}saves], r12d
        {_label}known:
        	mov rbx, rsp
        	sub rsp, 2752
        	and rsp, -64
        	cmp r12d, 1
        	jne {_label}old
        	xor eax, eax
        	lea rdi, [rsp+512]
        	mov ecx, 8
        	rep stosq
        	mov eax, 0xe7
        	xor edx, edx
        	xsave64 [rsp]
        	jmp {_label}saved
        {_label}old:
        	fxsave64 [rsp]
        {_label}saved:
        	mov {(windows ? "rcx" : "rdi")}, rbp
        	{(windows ? "sub rsp, 32" : "")}
        	call {pick}{(_target.Format == ObjectFormat.Elf ? " wrt ..plt" : "")}
        	{(windows ? "add rsp, 32" : "")}
        	mov [rbx+104], rax
        	cmp r12d, 1
        	jne {_label}older
        	mov eax, 0xe7
        	xor edx, edx
        	xrstor64 [rsp]
        	jmp {_label}restored
        {_label}older:
        	fxrstor64 [rsp]
        {_label}restored:
        	mov rsp, rbx
        	pop r12
        	pop r11
        	pop r10
        	pop r9
        	pop r8
        	pop rbp
        	pop rdi
        	pop rsi
        	pop rbx
        	pop rdx
        	pop rcx
        	popfq
        	pop rax
        	ret {RedZone}

        """;

    private string GnuEntry(string pick) => $"""
        	.att_syntax prefix
        	.data
        	.balign 4
        {_label}saves: .long 0
        	.text
        {_label}enter:
        	pushfq
        	cld
        	pushq %rcx
        	pushq %rdx
        	pushq %rbx
        	pushq %rsi
        	pushq %rdi
        	pushq %rbp
        	pushq %r8
        	pushq %r9
        	pushq %r10
        	pushq %r11
        	pushq %r12
        	movq %rax, %rbp
        	movl {_label}saves(%rip), %r12d
        	testl %r12d, %r12d
        	jnz {_label}known
        	movl $1, %eax
        	xorl %ecx, %ecx
        	cpuid
        	movl $2, %r12d
        	btl $27, %ecx
        	jnc {_label}found
        	movl $1, %r12d
        {_label}found:
        	movl %r12d, {_label}saves(%rip)
        {_label}known:
        	movq %rsp, %rbx
        	subq $2752, %rsp
        	andq $-64, %rsp
        	cmpl $1, %r12d
        	jne {_label}old
        	xorl %eax, %eax
        	leaq 512(%rsp), %rdi
        	movl $8, %ecx
        	rep stosq
        	movl $0xe7, %eax
        	xorl %edx, %edx
        	xsave64 (%rsp)
        	jmp {_label}saved
        {_label}old:
        	fxsave64 (%rsp)
        {_label}saved:
        	movq %rbp, %rdi
        	call {pick}{(_target.Format == ObjectFormat.Elf ? "@PLT" : "")}
        	movq %rax, 104(%rbx)
        	cmpl $1, %r12d
        	jne {_label}older
        	movl $0xe7, %eax
        	xorl %edx, %edx
        	xrstor64 (%rsp)
        	jmp {_label}restored
        {_label}older:
        	fxrstor64 (%rsp)
        {_label}restored:
        	movq %rbx, %rsp
        	popq %r12
        	popq %r11
        	popq %r10
        	popq %r9
        	popq %r8
        	popq %rbp
        	popq %rdi
        	popq %rsi
        	popq %rbx
        	popq %rdx
        	popq %rcx
        	popfq
        	popq %rax
        	ret ${RedZone}

        """;

    private string ArmEntry(string pick)
    {
        var text = new StringBuilder();
        text.Append("\t.text\n\t.balign 4\n").Append(_label).Append("enter:\n\tsub sp, sp, #688\n");
        Pairs("stp");
        text.Append("\tmrs x0, nzcv\n\tstr x0, [sp, #160]\n\tmov x0, x16\n\tbl ").Append(pick).Append("\n\tmov x16, x0\n\tldr x0, [sp, #160]\n\tmsr nzcv, x0\n");
        Pairs("ldp");
        return text.Append("\tadd sp, sp, #688\n\tbr x16\n").ToString();

        void Pairs(string instruction)
        {
            for (int i = 0; i < 16; i += 2)
            {
                text.Append(CultureInfo.InvariantCulture, $"\t{instruction} x{i}, x{i + 1}, [sp, #{i * 8}]\n");
            }

            text.Append(CultureInfo.InvariantCulture, $"\t{instruction} x18, x19, [sp, #128]\n\t{instruction} x29, x30, [sp, #144]\n");
            for (int i = 0; i < 32; i += 2)
            {
                text.Append(CultureInfo.InvariantCulture, $"\t{instruction} q{i}, q{i + 1}, [sp, #{176 + i * 16}]\n");
            }
        }
    }
}

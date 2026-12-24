using System.Text.RegularExpressions;

namespace MutateNet.Assembly;

/// <summary>The changes of x64 instructions, in AT&amp;T syntax, Intel syntax and NASM's language.</summary>
internal static partial class X64Mutators
{
    private static readonly Dictionary<string, (string To, string Id)> s_swaps = Swaps();

    // Condition codes: what each is called when negated, and with the boundary moved. The names of one meaning stay together.
    private static readonly Dictionary<string, (string Negated, string? Boundary)> s_conditions = new(StringComparer.Ordinal)
    {
        ["e"] = ("ne", null), ["ne"] = ("e", null), ["z"] = ("nz", null), ["nz"] = ("z", null),
        ["l"] = ("ge", "le"), ["le"] = ("g", "l"), ["g"] = ("le", "ge"), ["ge"] = ("l", "g"),
        ["nge"] = ("nl", "ng"), ["ng"] = ("nle", "nge"), ["nle"] = ("ng", "nl"), ["nl"] = ("nge", "nle"),
        ["b"] = ("ae", "be"), ["be"] = ("a", "b"), ["a"] = ("be", "ae"), ["ae"] = ("b", "a"),
        ["nae"] = ("nb", "na"), ["na"] = ("nbe", "nae"), ["nbe"] = ("na", "nb"), ["nb"] = ("nae", "nbe"),
        ["c"] = ("nc", null), ["nc"] = ("c", null), ["s"] = ("ns", null), ["ns"] = ("s", null),
    };

    private static readonly HashSet<string> s_flags =
    [
        "add", "sub", "cmp", "test", "and", "or", "xor", "adc", "sbb", "inc", "dec", "neg", "shl", "sal", "shr", "sar", "rol", "ror", "imul", "mul", "bt", "bts", "btr", "btc", "xadd", "cmpxchg",
        "comisd", "comiss", "ucomisd", "ucomiss", "vcomisd", "vcomiss", "vucomisd", "vucomiss", "ptest", "vptest", "bsf", "bsr", "tzcnt", "lzcnt", "popcnt",
    ];

    // After a comparison every condition has its usual meaning; elsewhere "below" is only the carry.
    private static readonly HashSet<string> s_comparisons = ["cmp", "sub", "comisd", "comiss", "ucomisd", "ucomiss", "vcomisd", "vcomiss", "vucomisd", "vucomiss"];

    private static readonly HashSet<string> s_moves = ["mov", "movss", "movsd", "movaps", "movapd", "movups", "movupd", "movdqa", "movdqu", "movd", "movq", "movlps", "movhps", "movlpd", "movhpd", "movbe"];

    /// <summary>The changes of an instruction.</summary>
    public static IEnumerable<Change> Find(IReadOnlyList<Statement> code, int at)
    {
        Statement s = code[at];
        IReadOnlyList<string> operands = s.Operands;
        string mnemonic = s.Mnemonic;
        if (operands.Any(o => o.Contains('@')) && !mnemonic.StartsWith("call", StringComparison.Ordinal))
        {
            yield break; // the linker rewrites some of these, and knows only the exact instruction
        }

        if (Condition(mnemonic) is { } condition)
        {
            foreach (Change change in Conditions(code, at, condition.Kind, condition.Code, condition.Suffix))
            {
                yield return change;
            }

            yield break;
        }

        (string name, string size) = Split(mnemonic, s.Intel);
        string destination = operands.Count == 0 ? "" : s.Intel ? operands[0] : operands[^1];
        string family = Family(destination);
        switch (name)
        {
            case "call":
                if (operands.Count == 1 && !CallMustStay(code, at, operands[0]))
                {
                    yield return new Change(AssemblyMutators.CallRemoval, "nop");
                }

                yield break;
            case "neg" or "not" when operands.Count == 1 && family is not "sp":
                yield return new Change(name == "neg" ? AssemblyMutators.NegRemoval : AssemblyMutators.NotRemoval, "nop");
                yield break;
            case "mul" or "div" or "idiv" when operands.Count == 1:
                // The one-operand forms: rdx:rax. The other way around, a multiplication would mostly fault.
                if (name != "mul")
                {
                    yield return new Change(AssemblyMutators.DivToMul, With(s, (name == "div" ? "mul" : "imul") + size));
                }

                yield break;
            case "imul" when operands.Count == 2 && (s.Intel ? operands[1] : operands[0]) is var factor && !IsNumber(factor, s.Intel):
                yield return new Change(AssemblyMutators.MulToAdd, With(s, "add" + size));
                yield break;
            case "imul" when operands.Count is 2 or 3:
                if (Incremented(s, s.Intel ? operands.Count - 1 : 0) is { } factorPlusOne)
                {
                    yield return new Change(AssemblyMutators.Number, factorPlusOne);
                }

                yield break;
            case "lea" when operands.Count == 2 && family is not ("sp" or "bp"):
                if (LongerAddress(s) is { } address)
                {
                    yield return new Change(AssemblyMutators.Number, address);
                }

                yield break;
        }

        if (SignExtension(s) is { } extension)
        {
            yield return extension;
            yield break;
        }

        if (s_swaps.TryGetValue(name, out (string To, string Id) swap) && operands.Count > 0 && family is not "sp" && !Clears(name, operands))
        {
            yield return new Change(swap.Id, With(s, swap.To + size));
            yield break;
        }

        if (name is "xor" or "sub" && operands.Count == 2 && Clears(name, operands) && Number(code, at, family) && IsWide(destination))
        {
            yield return new Change(AssemblyMutators.Number, s.Intel ? $"mov {destination}, 1" : $"mov $1, {destination}");
        }

        if ((s_moves.Contains(name) || name.StartsWith('v') && s_moves.Contains(name[1..]) || name is "movabs") && operands.Count == 2)
        {
            if (IsMemory(destination) && !OnStack(destination))
            {
                yield return new Change(AssemblyMutators.StoreRemoval, "nop");
            }

            // In AT&T syntax movq is also the plain move of 64 bits.
            if ((name is "mov" or "movabs" || name == "movq" && !s.Intel) && family is not "sp" && Number(code, at, family) && Incremented(s, s.Intel ? 1 : 0) is { } number)
            {
                yield return new Change(AssemblyMutators.Number, number);
            }
        }
    }

    private static IEnumerable<Change> Conditions(IReadOnlyList<Statement> code, int at, string kind, string condition, string suffix)
    {
        Statement s = code[at];
        (string negated, string? boundary) = s_conditions[condition];
        yield return new Change(AssemblyMutators.Negate, With(s, kind + negated + suffix));
        string? flags = AssemblyMutators.Before(code, at).Select(b => Split(b.Mnemonic, b.Intel).Name).FirstOrDefault(s_flags.Contains);

        // "test a, a" compares with 0, where js means less than.
        if (flags == "test" && condition is "s" or "ns")
        {
            boundary = condition == "s" ? "le" : "g";
        }

        // A conditional move picks one of two values that are the same at the boundary.
        bool carry = condition is "b" or "be" or "a" or "ae" or "nb" or "nbe" or "na" or "nae";
        if (boundary is not null && kind != "cmov" && (!carry || flags is null || s_comparisons.Contains(flags)))
        {
            yield return new Change(AssemblyMutators.Boundary, With(s, kind + boundary + suffix));
        }
    }

    /// <summary>The parts of jl, setl and cmovl; in AT&amp;T syntax cmovl can also end in the size of its operands.</summary>
    private static (string Kind, string Code, string Suffix)? Condition(string mnemonic)
    {
        foreach (string kind in (string[])["j", "set", "cmov"])
        {
            if (!mnemonic.StartsWith(kind, StringComparison.Ordinal))
            {
                continue;
            }

            string code = mnemonic[kind.Length..];
            if (s_conditions.ContainsKey(code))
            {
                return (kind, code, "");
            }

            if (kind == "cmov" && code.Length > 1 && code[^1] is 'w' or 'l' or 'q' && s_conditions.ContainsKey(code[..^1]))
            {
                return (kind, code[..^1], code[^1..]);
            }
        }

        return null;
    }

    /// <summary>A mnemonic without the size that AT&amp;T syntax can put after it (addq).</summary>
    private static (string Name, string Size) Split(string mnemonic, bool intel) =>
        !intel && !s_swaps.ContainsKey(mnemonic) && !s_moves.Contains(mnemonic) && !s_flags.Contains(mnemonic) && mnemonic.Length > 2 && mnemonic[^1] is 'b' or 'w' or 'l' or 'q'
            && mnemonic[..^1] is var name && (s_swaps.ContainsKey(name) || s_flags.Contains(name) || name is "mov" or "movabs" or "lea" or "not" or "div" or "idiv" or "call")
            ? (name, mnemonic[^1..])
            : (mnemonic, "");

    /// <summary>The instruction under another name.</summary>
    private static string With(Statement s, string mnemonic)
    {
        int at = s.Prefix.Length;
        return s.Prefix + mnemonic + s.Text[(at + s.Mnemonic.Length)..];
    }

    /// <summary>The instruction with 1 added to an operand that is a number; null when it is none.</summary>
    private static string? Incremented(Statement s, int operand)
    {
        string text = s.Operands[operand];
        string mark = !s.Intel && text.StartsWith('$') ? "$" : "";
        return (s.Intel || mark.Length > 0) && AssemblyMutators.Increment(text[mark.Length..]) is { } number ? Replaced(s, operand, mark + number) : null;
    }

    private static string Replaced(Statement s, int operand, string text) =>
        $"{s.Prefix}{s.Mnemonic} {string.Join(", ", s.Operands.Select((o, i) => i == operand ? text : o))}";

    private static bool IsNumber(string operand, bool intel) => intel ? operand.Length > 0 && char.IsAsciiDigit(operand[^1]) && (char.IsAsciiDigit(operand[0]) || operand[0] == '-') : operand.StartsWith('$');

    /// <summary>
    /// Whether another number in a register can show. Not in rax before a call, which can hold the number of vector
    /// arguments, nor where a part of the register is written soon after. The number of a system call must stay: another
    /// one could do harm.
    /// </summary>
    private static bool Number(IReadOnlyList<Statement> code, int at, string family)
    {
        if (family != "ax")
        {
            return !AssemblyMutators.After(code, at).Any(s => WritesPart(s, family));
        }

        return !AssemblyMutators.After(code, at).Any(s => WritesPart(s, family) || s.Mnemonic.StartsWith("call", StringComparison.Ordinal))
            && !BeforeSystemCall(code, at);
    }

    private static bool WritesPart(Statement s, string family)
    {
        string destination = s.Operands.Count == 0 ? "" : s.Intel ? s.Operands[0] : s.Operands[^1];
        return Family(destination) == family && !IsWide(destination);
    }

    private static bool BeforeSystemCall(IReadOnlyList<Statement> code, int at)
    {
        for (int i = at + 1; i < code.Count; i++)
        {
            string name = code[i].Mnemonic;
            if (name is "syscall" or "sysenter" or "int")
            {
                return true;
            }

            if (name is "ret" or "retq")
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>lea with 1 more: only for a sum of registers, not for the address of something with a name.</summary>
    private static string? LongerAddress(Statement s)
    {
        if (s.Intel)
        {
            Match address = IntelSum().Match(s.Operands[1]);
            return address.Success && !StackRegister().IsMatch(address.Value) ? Replaced(s, 1, $"{address.Groups["before"].Value}[{address.Groups["sum"].Value.Trim()}+1]") : null;
        }

        Match sum = AttSum().Match(s.Operands[0]);
        if (!sum.Success || StackRegister().IsMatch(sum.Value))
        {
            return null;
        }

        string offset = sum.Groups["offset"].Value;
        return (offset.Length == 0 ? "1" : AssemblyMutators.Increment(offset)) is { } more ? Replaced(s, 0, more + sum.Groups["registers"].Value) : null;
    }

    private static Change? SignExtension(Statement s)
    {
        string m = s.Mnemonic;
        string? to = m switch
        {
            "movsx" => "movzx",
            "movzx" => "movsx",
            "movsbw" or "movsbl" or "movsbq" or "movswl" or "movswq" => "movz" + m[4..],
            "movzbw" or "movzbl" or "movzbq" or "movzwl" or "movzwq" => "movs" + m[4..],
            _ => null,
        };
        if (to is not null && s.Operands.Count == 2)
        {
            return new Change(m.StartsWith("movs", StringComparison.Ordinal) ? AssemblyMutators.SignToZero : AssemblyMutators.ZeroToSign, With(s, to));
        }

        // A 32-bit move fills the upper half with zeros.
        return m switch
        {
            "movsxd" when s.Intel && s.Operands.Count == 2 && Half(s.Operands[0]) is { } low => new Change(AssemblyMutators.SignToZero, $"mov {low}, {s.Operands[1]}"),
            "movslq" when s.Operands.Count == 2 && Half(s.Operands[1]) is { } low => new Change(AssemblyMutators.SignToZero, $"movl {s.Operands[0]}, {low}"),
            "cdqe" or "cltq" => new Change(AssemblyMutators.SignToZero, s.Intel ? "mov eax, eax" : "movl %eax, %eax"),
            "cqo" or "cqto" or "cdq" or "cltd" => new Change(AssemblyMutators.SignToZero, s.Intel ? "mov edx, 0" : "movl $0, %edx"),
            _ => null,
        };
    }

    /// <summary>The lower 32 bits of a 64-bit register.</summary>
    private static string? Half(string register)
    {
        string mark = register.StartsWith('%') ? "%" : "";
        string name = register[mark.Length..].ToLowerInvariant();
        return name.Length < 2 || name[0] != 'r' ? null : char.IsAsciiDigit(name[1]) ? $"{mark}{name}d" : $"{mark}e{name[1..]}";
    }

    /// <summary>Whether an instruction only makes a register 0: xor eax, eax.</summary>
    private static bool Clears(string name, IReadOnlyList<string> operands)
    {
        string plain = name.TrimStart('v', 'p');
        if (!plain.StartsWith("xor", StringComparison.Ordinal) && !plain.StartsWith("sub", StringComparison.Ordinal) || operands.Count < 2)
        {
            // and or or with itself changes nothing: it sets the flags.
            return plain is "and" or "or" && operands.Count == 2 && string.Equals(operands[0], operands[1], StringComparison.OrdinalIgnoreCase);
        }

        // Of three operands, the two sources: one of them stands in the middle, and the last or the first is the result.
        return operands.Count == 2
            ? string.Equals(operands[0], operands[1], StringComparison.OrdinalIgnoreCase)
            : string.Equals(operands[1], operands[0], StringComparison.OrdinalIgnoreCase) || string.Equals(operands[1], operands[2], StringComparison.OrdinalIgnoreCase);
    }

    private static bool CallMustStay(IReadOnlyList<Statement> code, int at, string target)
    {
        string name = target.Split('@')[0].Trim();
        if (NeverReturns().IsMatch(name))
        {
            return true;
        }

        // "call next; next: pop rax" reads the program counter.
        return at + 1 < code.Count && code[at + 1].Labels.Any(l => name == l || name == l + "f");
    }

    private static bool IsMemory(string operand) => operand.Contains('[') || operand.Contains('(') || operand.Length > 0 && operand[0] is not ('%' or '$') && Family(operand).Length == 0 && !VectorRegister().IsMatch(operand);

    private static bool OnStack(string operand) => StackRegister().IsMatch(operand);

    private static bool IsWide(string register)
    {
        string name = register.TrimStart('%').ToLowerInvariant();
        return name.Length > 1 && (name[0] == 'e' || name[0] == 'r' && name[^1] is not ('b' or 'w'));
    }

    /// <summary>The register without its size: ax for rax, eax, ax, al and ah; empty for anything else.</summary>
    private static string Family(string operand)
    {
        string name = operand.TrimStart('%').ToLowerInvariant();
        if (!GeneralRegister().IsMatch(name))
        {
            return "";
        }

        return name[0] == 'r' && char.IsAsciiDigit(name[1]) ? name.TrimEnd('b', 'w', 'd')
            : name.Length == 3 && name[0] is 'r' or 'e' ? name[1..]
            : name is "sil" or "dil" or "bpl" or "spl" ? name[..2]
            : name[^1] is 'l' or 'h' ? name[..1] + "x"
            : name;
    }

    private static Dictionary<string, (string To, string Id)> Swaps()
    {
        var swaps = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["add"] = ("sub", AssemblyMutators.AddToSub),
            ["sub"] = ("add", AssemblyMutators.SubToAdd),
            ["adc"] = ("sbb", AssemblyMutators.AddToSub),
            ["sbb"] = ("adc", AssemblyMutators.SubToAdd),
            ["inc"] = ("dec", AssemblyMutators.IncToDec),
            ["dec"] = ("inc", AssemblyMutators.DecToInc),
            ["and"] = ("or", AssemblyMutators.AndToOr),
            ["or"] = ("and", AssemblyMutators.OrToAnd),
            ["xor"] = ("and", AssemblyMutators.XorToAnd),
            ["shl"] = ("shr", AssemblyMutators.LeftToRight),
            ["sal"] = ("shr", AssemblyMutators.LeftToRight),
            ["shr"] = ("shl", AssemblyMutators.RightToLeft),
            ["sar"] = ("shr", AssemblyMutators.ArithmeticToLogical),
            ["shlx"] = ("shrx", AssemblyMutators.LeftToRight),
            ["shrx"] = ("shlx", AssemblyMutators.RightToLeft),
            ["sarx"] = ("shrx", AssemblyMutators.ArithmeticToLogical),
            ["rol"] = ("ror", AssemblyMutators.RotateLeftToRight),
            ["ror"] = ("rol", AssemblyMutators.RotateRightToLeft),
        };
        void Vector(string from, string to, string id)
        {
            swaps[from] = (to, id);
            swaps["v" + from] = ("v" + to, id);
        }

        foreach (string type in (string[])["ss", "sd", "ps", "pd"])
        {
            Vector("add" + type, "sub" + type, AssemblyMutators.AddToSub);
            Vector("sub" + type, "add" + type, AssemblyMutators.SubToAdd);
            Vector("mul" + type, "div" + type, AssemblyMutators.MulToDiv);
            Vector("div" + type, "mul" + type, AssemblyMutators.DivToMul);
            Vector("min" + type, "max" + type, AssemblyMutators.MinToMax);
            Vector("max" + type, "min" + type, AssemblyMutators.MaxToMin);
            foreach (string order in (string[])["132", "213", "231"])
            {
                swaps[$"vfmadd{order}{type}"] = ($"vfmsub{order}{type}", AssemblyMutators.AddToSub);
                swaps[$"vfmsub{order}{type}"] = ($"vfmadd{order}{type}", AssemblyMutators.SubToAdd);
            }
        }

        foreach (string type in (string[])["ps", "pd"])
        {
            Vector("and" + type, "or" + type, AssemblyMutators.AndToOr);
            Vector("or" + type, "and" + type, AssemblyMutators.OrToAnd);
            Vector("xor" + type, "and" + type, AssemblyMutators.XorToAnd);
        }

        foreach (string type in (string[])["b", "w", "d", "q", "sb", "sw", "usb", "usw"])
        {
            Vector("padd" + type, "psub" + type, AssemblyMutators.AddToSub);
            Vector("psub" + type, "padd" + type, AssemblyMutators.SubToAdd);
        }

        foreach (string type in (string[])["sb", "sw", "sd", "ub", "uw", "ud"])
        {
            Vector("pmin" + type, "pmax" + type, AssemblyMutators.MinToMax);
            Vector("pmax" + type, "pmin" + type, AssemblyMutators.MaxToMin);
        }

        foreach (string type in (string[])["", "d", "q"])
        {
            // The forms with a size are AVX-512's, which has no others.
            foreach (string v in type.Length == 0 ? (string[])["", "v"] : ["v"])
            {
                swaps[$"{v}pand{type}"] = ($"{v}por{type}", AssemblyMutators.AndToOr);
                swaps[$"{v}por{type}"] = ($"{v}pand{type}", AssemblyMutators.OrToAnd);
                swaps[$"{v}pxor{type}"] = ($"{v}pand{type}", AssemblyMutators.XorToAnd);
            }
        }

        foreach (string type in (string[])["w", "d", "q"])
        {
            Vector("psll" + type, "psrl" + type, AssemblyMutators.LeftToRight);
            Vector("psrl" + type, "psll" + type, AssemblyMutators.RightToLeft);
        }

        Vector("psraw", "psrlw", AssemblyMutators.ArithmeticToLogical);
        Vector("psrad", "psrld", AssemblyMutators.ArithmeticToLogical);
        return swaps;
    }

    // Registers, scales and numbers only; a name would make it the address of something.
    [GeneratedRegex(@"^(?<before>[^\[]*)\[(?<sum>\s*(?:(?:r[a-z]{2}|r\d+|e[a-z]{2}|r\d+d|0x[0-9a-f]+|\d+)\s*[-+*]?\s*)+)\]$", RegexOptions.IgnoreCase)]
    private static partial Regex IntelSum();

    [GeneratedRegex(@"^(?<offset>-?(?:0x[0-9a-f]+|\d+)?)(?<registers>\([^)]*\))$", RegexOptions.IgnoreCase)]
    private static partial Regex AttSum();

    [GeneratedRegex(@"\b(?:[re]sp|[re]bp|[re]ip)\b", RegexOptions.IgnoreCase)]
    private static partial Regex StackRegister();

    [GeneratedRegex(@"^(?:[re]?(?:ax|bx|cx|dx|si|di|bp|sp)|[abcd][lh]|(?:si|di|bp|sp)l|r(?:[89]|1[0-5])[bwd]?)$")]
    private static partial Regex GeneralRegister();

    [GeneratedRegex(@"^(?:[xyz]?mm\d+|m\d+|k[0-7]|st\d?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex VectorRegister();

    [GeneratedRegex(@"^_*(?:exit|Exit|abort|quick_exit|longjmp|assert_fail|stack_chk_fail|tls_get_addr|cxa_throw|Unwind_Resume|ExitProcess)$")]
    private static partial Regex NeverReturns();
}

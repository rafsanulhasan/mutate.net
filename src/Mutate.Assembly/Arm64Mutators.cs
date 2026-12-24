using System.Text.RegularExpressions;

namespace MutateNet.Assembly;

/// <summary>The changes of Arm64 instructions.</summary>
internal static partial class Arm64Mutators
{
    private static readonly Dictionary<string, (string To, string Id)> s_swaps = new(StringComparer.Ordinal)
    {
        ["add"] = ("sub", AssemblyMutators.AddToSub),
        ["sub"] = ("add", AssemblyMutators.SubToAdd),
        ["adds"] = ("subs", AssemblyMutators.AddToSub),
        ["subs"] = ("adds", AssemblyMutators.SubToAdd),
        ["adc"] = ("sbc", AssemblyMutators.AddToSub),
        ["sbc"] = ("adc", AssemblyMutators.SubToAdd),
        ["adcs"] = ("sbcs", AssemblyMutators.AddToSub),
        ["sbcs"] = ("adcs", AssemblyMutators.SubToAdd),
        ["madd"] = ("msub", AssemblyMutators.AddToSub),
        ["msub"] = ("madd", AssemblyMutators.SubToAdd),
        ["mla"] = ("mls", AssemblyMutators.AddToSub),
        ["mls"] = ("mla", AssemblyMutators.SubToAdd),
        ["mul"] = ("add", AssemblyMutators.MulToAdd),
        ["sdiv"] = ("mul", AssemblyMutators.DivToMul),
        ["udiv"] = ("mul", AssemblyMutators.DivToMul),
        ["fadd"] = ("fsub", AssemblyMutators.AddToSub),
        ["fsub"] = ("fadd", AssemblyMutators.SubToAdd),
        ["fmadd"] = ("fmsub", AssemblyMutators.AddToSub),
        ["fmsub"] = ("fmadd", AssemblyMutators.SubToAdd),
        ["fmla"] = ("fmls", AssemblyMutators.AddToSub),
        ["fmls"] = ("fmla", AssemblyMutators.SubToAdd),
        ["fmul"] = ("fdiv", AssemblyMutators.MulToDiv),
        ["fdiv"] = ("fmul", AssemblyMutators.DivToMul),
        ["fmin"] = ("fmax", AssemblyMutators.MinToMax),
        ["fmax"] = ("fmin", AssemblyMutators.MaxToMin),
        ["fminnm"] = ("fmaxnm", AssemblyMutators.MinToMax),
        ["fmaxnm"] = ("fminnm", AssemblyMutators.MaxToMin),
        ["smin"] = ("smax", AssemblyMutators.MinToMax),
        ["smax"] = ("smin", AssemblyMutators.MaxToMin),
        ["umin"] = ("umax", AssemblyMutators.MinToMax),
        ["umax"] = ("umin", AssemblyMutators.MaxToMin),
        ["and"] = ("orr", AssemblyMutators.AndToOr),
        ["orr"] = ("and", AssemblyMutators.OrToAnd),
        ["eor"] = ("and", AssemblyMutators.XorToAnd),
        ["lsl"] = ("lsr", AssemblyMutators.LeftToRight),
        ["lsr"] = ("lsl", AssemblyMutators.RightToLeft),
        ["asr"] = ("lsr", AssemblyMutators.ArithmeticToLogical),
        ["ushr"] = ("shl", AssemblyMutators.RightToLeft),
        ["shl"] = ("ushr", AssemblyMutators.LeftToRight),
        ["sshr"] = ("ushr", AssemblyMutators.ArithmeticToLogical),
        ["cbz"] = ("cbnz", AssemblyMutators.Negate),
        ["cbnz"] = ("cbz", AssemblyMutators.Negate),
        ["tbz"] = ("tbnz", AssemblyMutators.Negate),
        ["tbnz"] = ("tbz", AssemblyMutators.Negate),
        ["ldrb"] = ("ldrsb", AssemblyMutators.ZeroToSign),
        ["ldrh"] = ("ldrsh", AssemblyMutators.ZeroToSign),
        ["ldurb"] = ("ldursb", AssemblyMutators.ZeroToSign),
        ["ldurh"] = ("ldursh", AssemblyMutators.ZeroToSign),
        ["uxtb"] = ("sxtb", AssemblyMutators.ZeroToSign),
        ["uxth"] = ("sxth", AssemblyMutators.ZeroToSign),
    };

    // Signed loads and extensions into a 64-bit register: without the sign they write its 32-bit half, which clears the rest.
    private static readonly Dictionary<string, string> s_unsigned = new(StringComparer.Ordinal)
    {
        ["ldrsb"] = "ldrb", ["ldrsh"] = "ldrh", ["ldrsw"] = "ldr", ["ldursb"] = "ldurb", ["ldursh"] = "ldurh", ["ldursw"] = "ldur", ["sxtb"] = "uxtb", ["sxth"] = "uxth", ["sxtw"] = "mov",
    };

    private static readonly Dictionary<string, (string Negated, string? Boundary)> s_conditions = new(StringComparer.Ordinal)
    {
        ["eq"] = ("ne", null), ["ne"] = ("eq", null), ["mi"] = ("pl", null), ["pl"] = ("mi", null),
        ["lt"] = ("ge", "le"), ["le"] = ("gt", "lt"), ["gt"] = ("le", "ge"), ["ge"] = ("lt", "gt"),
        ["lo"] = ("hs", "ls"), ["ls"] = ("hi", "lo"), ["hi"] = ("ls", "hs"), ["hs"] = ("lo", "hi"),
        ["cc"] = ("cs", "ls"), ["cs"] = ("cc", "hi"),
    };

    private static readonly HashSet<string> s_flags = ["cmp", "cmn", "ccmp", "ccmn", "fcmp", "fcmpe", "fccmp", "tst", "ands", "bics", "adds", "subs", "adcs", "sbcs", "negs", "ngcs"];

    /// <summary>The changes of an instruction.</summary>
    public static IEnumerable<Change> Find(IReadOnlyList<Statement> code, int at)
    {
        Statement s = code[at];
        IReadOnlyList<string> operands = s.Operands;
        string mnemonic = s.Mnemonic;
        string destination = operands.Count > 0 ? operands[0] : "";

        // b.lt can also be written blt. The conditional sets and selects have the condition last.
        string branch = mnemonic.StartsWith("b.", StringComparison.Ordinal) ? mnemonic[2..] : mnemonic.StartsWith('b') ? mnemonic[1..] : "";
        if (s_conditions.TryGetValue(branch, out (string Negated, string? Boundary) condition))
        {
            string start = mnemonic[..^branch.Length];
            yield return new Change(AssemblyMutators.Negate, With(s, start + condition.Negated));
            if (condition.Boundary is not null && Compares(code, at, branch))
            {
                yield return new Change(AssemblyMutators.Boundary, With(s, start + condition.Boundary));
            }

            yield break;
        }

        if (mnemonic is "cset" or "csetm" or "csel" or "csinc" or "csinv" or "csneg" or "cinc" or "cinv" or "cneg" or "fcsel" && operands.Count > 1 && s_conditions.TryGetValue(operands[^1].ToLowerInvariant(), out condition))
        {
            yield return new Change(AssemblyMutators.Negate, WithLast(s, condition.Negated));
            if (condition.Boundary is not null && mnemonic is "cset" or "csetm" && Compares(code, at, operands[^1].ToLowerInvariant()))
            {
                yield return new Change(AssemblyMutators.Boundary, WithLast(s, condition.Boundary!));
            }

            yield break;
        }

        if (operands.Any(o => o.Contains(':') || o.Contains('@')))
        {
            yield break; // a part of an address, which the linker fills in
        }

        switch (mnemonic)
        {
            case "bl" or "blr":
                if (operands.Count == 1 && !NeverReturns().IsMatch(operands[0]))
                {
                    yield return new Change(AssemblyMutators.CallRemoval, "nop");
                }

                yield break;
            case "neg" or "mvn" when operands.Count == 2 && !destination.Contains('.', StringComparison.Ordinal):
                yield return new Change(mnemonic == "neg" ? AssemblyMutators.NegRemoval : AssemblyMutators.NotRemoval, With(s, "mov"));
                yield break;
            case "fneg" when operands.Count == 2 && !destination.Contains('.', StringComparison.Ordinal):
                yield return new Change(AssemblyMutators.NegRemoval, With(s, "fmov"));
                yield break;
            case "mov" or "movz":
                if (operands.Count == 2 && !IsStack(destination) && !(Number().Match(destination).Value is "8" or "16" && BeforeSystemCall(code, at))
                    && Digits().Match(operands[1]) is { Success: true } number && AssemblyMutators.Increment(number.Groups["number"].Value) is { } more)
                {
                    yield return new Change(AssemblyMutators.Number, WithLast(s, number.Groups["mark"].Value + more));
                }

                yield break;
            case "str" or "strb" or "strh" or "stur" or "sturb" or "sturh" or "stp":
                // One that also moves the pointer has to stay.
                if (operands.Count > 1 && operands[^1].EndsWith(']') && !IsStack(operands[^1]))
                {
                    yield return new Change(AssemblyMutators.StoreRemoval, "nop");
                }

                yield break;
        }

        if (s_unsigned.TryGetValue(mnemonic, out string? unsigned) && operands.Count > 1)
        {
            string low = destination[0] is 'x' or 'X' ? "w" + destination[1..] : destination;
            yield return new Change(AssemblyMutators.SignToZero, $"{unsigned} {string.Join(", ", operands.Skip(1).Prepend(low))}");
            yield break;
        }

        if (!s_swaps.TryGetValue(mnemonic, out (string To, string Id) swap) || operands.Count < 2 || operands.Take(2).Any(IsStack))
        {
            yield break;
        }

        // There is no addition or division with one element of a vector, and xzr makes these a plain move or a 0.
        bool element = operands[^1].EndsWith(']') && mnemonic is "mul" or "fmul";
        bool same = operands.Count == 3 && string.Equals(operands[1], operands[2], StringComparison.OrdinalIgnoreCase) && mnemonic is "eor" or "sub" or "and" or "orr";
        bool zero = mnemonic is "and" or "orr" or "eor" or "mul" && operands.Skip(1).Any(o => o.ToLowerInvariant() is "xzr" or "wzr");
        if (!element && !same && !zero)
        {
            yield return new Change(swap.Id, With(s, swap.To));
        }
    }

    /// <summary>Whether the flags come from a comparison, where a condition has its usual meaning.</summary>
    private static bool Compares(IReadOnlyList<Statement> code, int at, string condition)
    {
        string? flags = AssemblyMutators.Before(code, at).Select(b => b.Mnemonic).FirstOrDefault(s_flags.Contains);
        bool carry = condition is "lo" or "ls" or "hi" or "hs" or "cc" or "cs";
        return !carry || flags is null or "cmp" or "ccmp" or "subs" or "fcmp" or "fcmpe" or "fccmp";
    }

    private static bool BeforeSystemCall(IReadOnlyList<Statement> code, int at)
    {
        for (int i = at + 1; i < code.Count && code[i].Mnemonic != "ret"; i++)
        {
            if (code[i].Mnemonic == "svc")
            {
                return true;
            }
        }

        return false;
    }

    private static string With(Statement s, string mnemonic) => mnemonic + s.Text[s.Mnemonic.Length..];

    private static string WithLast(Statement s, string operand) => $"{s.Mnemonic} {string.Join(", ", s.Operands.SkipLast(1).Append(operand))}";

    private static bool IsStack(string operand) => Stack().IsMatch(operand);

    [GeneratedRegex(@"\b(?:w?sp|x29|fp)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Stack();

    [GeneratedRegex(@"\d+$")]
    private static partial Regex Number();

    [GeneratedRegex(@"^(?<mark>#?)(?<number>-?(?:0[xX][0-9a-fA-F]+|\d+))$")]
    private static partial Regex Digits();

    [GeneratedRegex(@"^_*(?:exit|Exit|abort|quick_exit|longjmp|assert_fail|stack_chk_fail|cxa_throw|Unwind_Resume)$")]
    private static partial Regex NeverReturns();
}

using System.Globalization;
using System.Text.RegularExpressions;
using MutateNet.Core;

namespace MutateNet.Assembly;

/// <summary>One change of an instruction.</summary>
/// <param name="MutatorId">The mutator.</param>
/// <param name="Text">The new instruction.</param>
internal readonly record struct Change(string MutatorId, string Text);

/// <summary>The mutators of assembly code, and what the two processors' rules share.</summary>
public static partial class AssemblyMutators
{
    internal const string AddToSub = "asm.add-to-sub";
    internal const string SubToAdd = "asm.sub-to-add";
    internal const string IncToDec = "asm.inc-to-dec";
    internal const string DecToInc = "asm.dec-to-inc";
    internal const string MulToAdd = "asm.mul-to-add";
    internal const string MulToDiv = "asm.mul-to-div";
    internal const string DivToMul = "asm.div-to-mul";
    internal const string MinToMax = "asm.min-to-max";
    internal const string MaxToMin = "asm.max-to-min";
    internal const string AndToOr = "asm.and-to-or";
    internal const string OrToAnd = "asm.or-to-and";
    internal const string XorToAnd = "asm.xor-to-and";
    internal const string LeftToRight = "asm.shl-to-shr";
    internal const string RightToLeft = "asm.shr-to-shl";
    internal const string ArithmeticToLogical = "asm.sar-to-shr";
    internal const string RotateLeftToRight = "asm.rol-to-ror";
    internal const string RotateRightToLeft = "asm.ror-to-rol";
    internal const string Negate = "asm.condition-negate";
    internal const string Boundary = "asm.condition-boundary";
    internal const string NegRemoval = "asm.neg-removal";
    internal const string NotRemoval = "asm.not-removal";
    internal const string SignToZero = "asm.sign-to-zero-extend";
    internal const string ZeroToSign = "asm.zero-to-sign-extend";
    internal const string Number = "asm.number-increment";
    internal const string StoreRemoval = "asm.store-removal";
    internal const string CallRemoval = "asm.call-removal";

    /// <summary>How far to look for the instruction that uses or sets something.</summary>
    internal const int Near = 8;

    /// <summary>Every mutator.</summary>
    public static IReadOnlyList<MutatorDescriptor> All { get; } =
    [
        Describe(AddToSub, "arithmetic", "Replace an addition with a subtraction (x64 add, Arm64 fadd, vectors too)"),
        Describe(SubToAdd, "arithmetic", "Replace a subtraction with an addition"),
        Describe(IncToDec, "arithmetic", "Replace inc with dec"),
        Describe(DecToInc, "arithmetic", "Replace dec with inc"),
        Describe(MulToAdd, "arithmetic", "Replace an integer multiplication with an addition"),
        Describe(MulToDiv, "arithmetic", "Replace a floating-point multiplication with a division"),
        Describe(DivToMul, "arithmetic", "Replace a division with a multiplication"),
        Describe(MinToMax, "arithmetic", "Replace a minimum with a maximum"),
        Describe(MaxToMin, "arithmetic", "Replace a maximum with a minimum"),
        Describe(AndToOr, "bitwise", "Replace a bitwise and with an or"),
        Describe(OrToAnd, "bitwise", "Replace a bitwise or with an and"),
        Describe(XorToAnd, "bitwise", "Replace a bitwise exclusive or with an and"),
        Describe(LeftToRight, "bitwise", "Replace a shift to the left with a logical shift to the right"),
        Describe(RightToLeft, "bitwise", "Replace a logical shift to the right with a shift to the left"),
        Describe(ArithmeticToLogical, "bitwise", "Replace an arithmetic shift to the right, which keeps the sign, with a logical one"),
        Describe(RotateLeftToRight, "bitwise", "Replace a rotation to the left with one to the right"),
        Describe(RotateRightToLeft, "bitwise", "Replace a rotation to the right with one to the left"),
        Describe(Negate, "condition", "Turn the condition of a jump, a set or a conditional move around (jl to jge)"),
        Describe(Boundary, "condition", "Move the boundary of a comparison (jl to jle)"),
        Describe(NegRemoval, "unary", "Remove a negation"),
        Describe(NotRemoval, "unary", "Remove a bitwise not"),
        Describe(SignToZero, "extension", "Fill the upper bits with zeros instead of the sign (movsx to movzx)"),
        Describe(ZeroToSign, "extension", "Fill the upper bits with the sign instead of zeros (movzx to movsx)"),
        Describe(Number, "number", "Add 1 to a number that is loaded, multiplied by or added in an address calculation"),
        Describe(StoreRemoval, "statement", "Remove a store to memory, except to the stack"),
        Describe(CallRemoval, "statement", "Remove a call"),
    ];

    private static MutatorDescriptor Describe(string id, string group, string description) => new(id, group, description);

    /// <summary>Whether an id or a pattern such as <c>asm.*</c> names a mutator.</summary>
    internal static bool Matches(string pattern, string id) =>
        pattern.EndsWith(".*", StringComparison.Ordinal) ? id.StartsWith(pattern[..^1], StringComparison.Ordinal) : string.Equals(pattern, id, StringComparison.Ordinal);

    /// <summary>The changes of one statement; none when it cannot be changed.</summary>
    internal static IEnumerable<Change> Find(IReadOnlyList<Statement> code, int at, Processor processor)
    {
        Statement s = code[at];
        if (!s.Open || s.Mnemonic.Length == 0 || (s.Intel ? IntelPosition() : GnuPosition()).IsMatch(s.Text) || Follows(code, at))
        {
            return [];
        }

        return processor == Processor.X64 ? X64Mutators.Find(code, at) : Arm64Mutators.Find(code, at);
    }

    /// <summary>Whether the statement belongs to a prefix that stands on its own in front of it (<c>rep; movsb</c>).</summary>
    private static bool Follows(IReadOnlyList<Statement> code, int at) =>
        at > 0 && code[at - 1] is { Operands.Count: 0, Mnemonic: "lock" or "rep" or "repe" or "repz" or "repne" or "repnz" or "notrack" or "bnd" or "data16" or "xacquire" or "xrelease" };

    /// <summary>The instructions after one that always run next, a few at most: up to a label or a jump that is always taken.</summary>
    internal static IEnumerable<Statement> After(IReadOnlyList<Statement> code, int at)
    {
        for (int i = at + 1, seen = 0; i < code.Count && seen < Near && code[i].Labels.Count == 0; i++)
        {
            if (code[i].Mnemonic.Length > 0)
            {
                seen++;
                yield return code[i];
                if (code[i].Mnemonic is "ret" or "retq" or "jmp" or "b" or "br")
                {
                    yield break;
                }
            }
        }
    }

    /// <summary>The instructions before one, the nearest first, a few at most and back to a label.</summary>
    internal static IEnumerable<Statement> Before(IReadOnlyList<Statement> code, int at)
    {
        for (int i = at, seen = 0; i > 0 && seen < Near && code[i].Labels.Count == 0; i--)
        {
            if (code[i - 1].Mnemonic.Length > 0)
            {
                seen++;
                yield return code[i - 1];
            }
        }
    }

    /// <summary>A number written in digits, plus 1, in the same base; null for anything else.</summary>
    internal static string? Increment(string number)
    {
        if (long.TryParse(number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value))
        {
            // A leading 0 means octal to one assembler and nothing to the other.
            return value == long.MaxValue || number.TrimStart('-') is { Length: > 1 } digits && digits[0] == '0' ? null : (value + 1).ToString(CultureInfo.InvariantCulture);
        }

        return number.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && ulong.TryParse(number.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong hex) && hex != ulong.MaxValue
            ? "0x" + (hex + 1).ToString("x", CultureInfo.InvariantCulture)
            : null;
    }

    // The assembler's own position, on its own or in a sum: "." and in Intel syntax "$". In AT&T syntax "$" marks a number.
    [GeneratedRegex(@"(?<![\w.$%)\]])\.(?=\s*(?:[-+,)\]]|$))")]
    private static partial Regex GnuPosition();

    [GeneratedRegex(@"(?<![\w.$%)\]])(?:\.|\$\$?)(?=\s*(?:[-+,)\]]|$))")]
    private static partial Regex IntelPosition();
}

using MutateNet.Core;

namespace MutateNet.FSharp;

/// <summary>The F# mutators. Ids follow the C# module's where the change is the same.</summary>
internal static class FSharpMutators
{
    /// <summary>The text an empty string literal becomes.</summary>
    public const string FillText = "mutate.net";

    /// <summary>Binary operators by compiled name: the operator's text and what it becomes.</summary>
    public static readonly IReadOnlyDictionary<string, (string Symbol, (string Id, string To)[] Targets)> Binary =
        new Dictionary<string, (string, (string, string)[])>(StringComparer.Ordinal)
        {
            ["op_Addition"] = ("+", [("arith.plus-to-minus", "-")]),
            ["op_Subtraction"] = ("-", [("arith.minus-to-plus", "+")]),
            ["op_Multiply"] = ("*", [("arith.mul-to-div", "/")]),
            ["op_Division"] = ("/", [("arith.div-to-mul", "*")]),
            ["op_Modulus"] = ("%", [("arith.mod-to-mul", "*")]),
            ["op_LessThan"] = ("<", [("rel.lt-to-le", "<="), ("rel.lt-to-ge", ">=")]),
            ["op_LessThanOrEqual"] = ("<=", [("rel.le-to-lt", "<"), ("rel.le-to-gt", ">")]),
            ["op_GreaterThan"] = (">", [("rel.gt-to-ge", ">="), ("rel.gt-to-le", "<=")]),
            ["op_GreaterThanOrEqual"] = (">=", [("rel.ge-to-gt", ">"), ("rel.ge-to-lt", "<")]),
            ["op_Equality"] = ("=", [("eq.eq-to-ne", "<>")]),
            ["op_Inequality"] = ("<>", [("eq.ne-to-eq", "=")]),
            ["op_BooleanAnd"] = ("&&", [("logic.and-to-or", "||")]),
            ["op_BooleanOr"] = ("||", [("logic.or-to-and", "&&")]),
            ["op_BitwiseAnd"] = ("&&&", [("bit.and-to-or", "|||")]),
            ["op_BitwiseOr"] = ("|||", [("bit.or-to-and", "&&&")]),
        };

    /// <summary>Every F# mutator.</summary>
    public static IReadOnlyList<MutatorDescriptor> All { get; } = Build();

    private static List<MutatorDescriptor> Build()
    {
        var all = new List<MutatorDescriptor>();
        foreach ((string symbol, (string Id, string To)[] targets) in Binary.Values)
        {
            foreach ((string id, string to) in targets)
            {
                all.Add(new MutatorDescriptor(id, Group(id), $"{symbol} → {to}"));
            }
        }

        all.Add(new("unary.remove-negate", "unary", "-x → x"));
        all.Add(new("logic.remove-not", "logical", "not x → x"));
        all.Add(new("bool.true-to-false", "boolean", "true → false"));
        all.Add(new("bool.false-to-true", "boolean", "false → true"));
        all.Add(new("conditional.negate", "conditional", "if c then → if not (c) then"));
        all.Add(new("string.to-empty", "string", "\"text\" → \"\""));
        all.Add(new("string.empty-to-filled", "string", $"\"\" → \"{FillText}\""));
        all.Add(new("number.to-zero", "number", "a number literal → 0"));
        all.Add(new("number.zero-to-one", "number", "0 → 1"));
        all.Add(new("collection.list-to-empty", "collection", "[ a; b ] → []"));
        all.Add(new("collection.array-to-empty", "collection", "[| a; b |] → [||]"));
        return all;
    }

    private static string Group(string id) => id.Split('.')[0] switch
    {
        "arith" => "arithmetic",
        "rel" => "relational",
        "eq" => "equality",
        "logic" => "logical",
        "bit" => "bitwise",
        string other => other,
    };
}

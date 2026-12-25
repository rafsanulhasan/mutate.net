using MutateNet.Core;

namespace MutateNet.FSharp;

/// <summary>
/// The F# mutators. Ids follow the C# module's where the change is the same (<c>List.head</c> → <c>List.last</c> is
/// <c>linq.first-to-last</c>, as <c>First()</c> → <c>Last()</c> is), so exclusions and disable comments carry over.
/// </summary>
internal static class FSharpMutators
{
    /// <summary>The text an empty string literal becomes.</summary>
    public const string FillText = "mutate.net";

    /// <summary>The default value of whatever type the context asks for.</summary>
    public const string Default = "Unchecked.defaultof<_>";

    /// <summary>Binary operators by compiled name: the operator's text and what it becomes.</summary>
    public static readonly IReadOnlyDictionary<string, (string Symbol, (string Id, string To)[] Targets)> Binary =
        new Dictionary<string, (string, (string, string)[])>(StringComparer.Ordinal)
        {
            ["op_Addition"] = ("+", [("arith.plus-to-minus", "-")]),
            ["op_Subtraction"] = ("-", [("arith.minus-to-plus", "+")]),
            ["op_Multiply"] = ("*", [("arith.mul-to-div", "/")]),
            ["op_Division"] = ("/", [("arith.div-to-mul", "*")]),
            ["op_Modulus"] = ("%", [("arith.mod-to-mul", "*")]),
            ["op_LessThan"] = ("<", [("rel.lt-to-le", "<="), ("rel.lt-to-ge", ">="), ("rel.lt-to-gt", ">"), ("rel.lt-to-eq", "="), ("rel.lt-to-ne", "<>")]),
            ["op_LessThanOrEqual"] = ("<=", [("rel.le-to-lt", "<"), ("rel.le-to-gt", ">"), ("rel.le-to-ge", ">="), ("rel.le-to-eq", "="), ("rel.le-to-ne", "<>")]),
            ["op_GreaterThan"] = (">", [("rel.gt-to-ge", ">="), ("rel.gt-to-le", "<="), ("rel.gt-to-lt", "<"), ("rel.gt-to-eq", "="), ("rel.gt-to-ne", "<>")]),
            ["op_GreaterThanOrEqual"] = (">=", [("rel.ge-to-gt", ">"), ("rel.ge-to-lt", "<"), ("rel.ge-to-le", "<="), ("rel.ge-to-eq", "="), ("rel.ge-to-ne", "<>")]),
            ["op_Equality"] = ("=", [("eq.eq-to-ne", "<>"), ("eq.eq-to-lt", "<"), ("eq.eq-to-le", "<="), ("eq.eq-to-gt", ">"), ("eq.eq-to-ge", ">=")]),
            ["op_Inequality"] = ("<>", [("eq.ne-to-eq", "="), ("eq.ne-to-lt", "<"), ("eq.ne-to-le", "<="), ("eq.ne-to-gt", ">"), ("eq.ne-to-ge", ">=")]),
            ["op_BooleanAnd"] = ("&&", [("logic.and-to-or", "||")]),
            ["op_BooleanOr"] = ("||", [("logic.or-to-and", "&&")]),
            ["op_BitwiseAnd"] = ("&&&", [("bit.and-to-or", "|||")]),
            ["op_BitwiseOr"] = ("|||", [("bit.or-to-and", "&&&")]),
            ["op_ExclusiveOr"] = ("^^^", [("bit.xor-to-and", "&&&")]),
            ["op_LeftShift"] = ("<<<", [("bit.shl-to-shr", ">>>")]),
            ["op_RightShift"] = (">>>", [("bit.shr-to-shl", "<<<")]),
        };

    // The relational swaps of the default profile; the other pairs are the strong profile's operator matrix, as for C#.
    private static readonly HashSet<string> s_defaultRelational = new(StringComparer.Ordinal)
    {
        "rel.lt-to-le", "rel.lt-to-ge", "rel.le-to-lt", "rel.le-to-gt", "rel.gt-to-ge", "rel.gt-to-le", "rel.ge-to-gt", "rel.ge-to-lt",
        "eq.eq-to-ne", "eq.ne-to-eq",
    };

    /// <summary>Every F# mutator.</summary>
    public static IReadOnlyList<MutatorDescriptor> All { get; } = Build();

    private static readonly Dictionary<string, MutatorDescriptor> s_byId = All.ToDictionary(d => d.Id, StringComparer.Ordinal);

    /// <summary>The description of a mutator.</summary>
    public static string Describe(string id) => s_byId[id].Description;

    /// <summary>A predicate over mutator ids for a run's profile, level, includes and exclusions.</summary>
    public static Func<string, bool> Selection(MutationFilter filter)
    {
        HashSet<string> enabled = [.. All.Where(d => MutatorProfiles.IsEnabled(d, filter)).Select(d => d.Id)];
        return enabled.Contains;
    }

    private static List<MutatorDescriptor> Build()
    {
        var all = new List<MutatorDescriptor>();
        void Add(string id, string description, MutatorProfile profile = MutatorProfile.Default) => all.Add(new MutatorDescriptor(id, Group(id), description)
        {
            Profile = profile,
        });

        foreach ((string symbol, (string Id, string To)[] targets) in Binary.Values)
        {
            foreach ((string id, string to) in targets)
            {
                bool relational = id.StartsWith("rel.", StringComparison.Ordinal) || id.StartsWith("eq.", StringComparison.Ordinal);
                Add(id, $"{symbol} → {to}", relational && !s_defaultRelational.Contains(id) ? MutatorProfile.Strong : MutatorProfile.Default);
            }
        }

        Add("bit.xor-to-not", "a ^^^ b → ~~~(a ^^^ b)");
        Add("unary.remove-negate", "-x → x");
        Add("unary.plus-to-minus", "+x → -x");
        Add("unary.remove-bitwise-not", "~~~x → x");
        Add("logic.remove-not", "not x → x");
        Add("bool.true-to-false", "true → false");
        Add("bool.false-to-true", "false → true");
        Add("conditional.to-true", "condition → true");
        Add("conditional.to-false", "condition → false");
        Add("conditional.negate", "if c then → if not (c) then");
        Add("null.coalesce-left", "defaultArg a b, Option.defaultValue b a → Option.get a");
        Add("null.coalesce-right", "defaultArg a b, Option.defaultValue b a → b");
        Add("pattern.negate", "x :? T → not (x :? T)");
        Add("pattern.or-to-and", "| P | Q → | P & Q");
        Add("pattern.and-to-or", "| P & Q → | P | Q");
        Add("string.to-empty", "\"text\" → \"\"");
        Add("string.empty-to-filled", $"\"\" → \"{FillText}\"");
        Add("string.interpolated-to-empty", "$\"...\" → \"\"");
        Add("string.empty-field-to-filled", $"String.Empty → \"{FillText}\"");
        Add("string.isnullor-to-null-check", "String.IsNullOrEmpty s → isNull s");
        Add("string.isnullorempty-to-empty-check", "String.IsNullOrEmpty s → s = \"\"");
        Add("string.isnullorwhitespace-to-isnullorempty", "String.IsNullOrWhiteSpace s → String.IsNullOrEmpty s");
        Add("string.isnullorwhitespace-to-blank-check", "String.IsNullOrWhiteSpace s → s is not null and s.Trim() = \"\"");
        Add("string.trim-to-empty", "s.Trim() → \"\"");
        Add("string.substring-to-empty", "s.Substring i → \"\"");
        Add("string.elementat-to-nul", "s.ElementAt i → '\\000'");
        Add("number.to-zero", "a number literal → 0");
        Add("number.zero-to-one", "0 → 1");
        Add("collection.list-to-empty", "[ a; b ] → []");
        Add("collection.array-to-empty", "[| a; b |] → [||]");
        Add("collection.empty-list-to-default", $"[] → [ {Default} ]");
        Add("collection.empty-array-to-default", $"[||] → [| {Default} |]");
        Add("initializer.object-to-empty", "T(A = 1) → T(), where A is a property");
        Add("block.remove", "{ body } → () (or the default value)");
        Add("statement.remove-void-call", "remove a call that returns unit");
        Add("statement.remove-expression", "remove an assignment, a do! or a call piped to ignore");
        Add("statement.remove-throw", "remove a raise, failwith, invalidArg, invalidOp or nullArg in statement position");
        Add("statement.remove-yield-return", "remove a yield or yield!");
        Add("checked.remove", "Checked.int x → int x (and the Checked operators)");
        Add("async.configure-await-capture", "ConfigureAwait(false) → resume on the caller's context (always, when a context is captured)");
        Add("async.configure-await-release", "ConfigureAwait(true) → resume off the caller's context (always on the thread pool when a context is captured)");
        Add(LeftoverTasks.WhenAllToWhenAny, "Task.WhenAll() → Task.WhenAny()");
        Add("async.whenany-to-whenall", "Task.WhenAny() → Task.WhenAll()");
        Add("parallel.first-item-only", "Parallel.ForEach and Parallel.ForEachAsync handle only the first item");
        Add("parallel.ignore-failures", "the exceptions of Parallel.ForEachAsync are lost");

        foreach (var swap in FSharpSwaps.Functions.Values.SelectMany(s => s).Select(s => (s.Id, s.Description))
            .Concat(FSharpSwaps.Methods.Values.SelectMany(s => s).Select(s => (s.Id, Description: (string?)$"{s.From}() → {s.To}()"))).DistinctBy(s => s.Id))
        {
            if (!swap.Id.StartsWith("rx.", StringComparison.Ordinal) && all.All(d => d.Id != swap.Id))
            {
                Add(swap.Id, swap.Description!);
            }
        }

        all.AddRange(RegexPatternMutations.Descriptors);
        all.AddRange(ReactiveOperators.Descriptors);

        Add("store.reducer.ignore-action", "a reducer or an Elmish update returns the state it was given");
        Add("store.reducer.drop-update", "a reducer or an Elmish update keeps the old value of one field of the state");
        Add("store.effect.ignore-action", "an effect does nothing: it returns Task.CompletedTask");
        Add("store.effect.drop-command", "model, Cmd.ofMsg m → model, Cmd.none");
        Add("store.dispatch.twice", "dispatch an action two times", MutatorProfile.Strong);
        Add("store.middleware.allow-action", "MayDispatchAction returns true");
        Add("store.middleware.block-action", "MayDispatchAction returns false");

        Add("constant.increment", "n → n + 1", MutatorProfile.All);
        Add("constant.negate", "n → -n", MutatorProfile.All);
        Add("switch.remove-arm", "remove a match arm (not the _ arm)", MutatorProfile.Strong);
        Add("with.remove", "{ x with A = 1 } → x", MutatorProfile.Strong);
        Add("time.add-negate", "d.AddDays n → d.AddDays -n", MutatorProfile.Strong);
        Add("time.add-to-subtract", "d.Add t → d.Subtract t", MutatorProfile.Strong);
        Add("time.subtract-to-add", "d.Subtract t → d.Add t", MutatorProfile.Strong);
        Add("comparison.ignore-case", "StringComparison.Ordinal → OrdinalIgnoreCase (and every case-sensitive comparison)", MutatorProfile.Strong);
        Add("comparison.match-case", "StringComparison.OrdinalIgnoreCase → Ordinal (and every case-insensitive comparison)", MutatorProfile.Strong);
        Add("comparison.culture-swap", "StringComparison.CurrentCulture ↔ InvariantCulture (with or without IgnoreCase)", MutatorProfile.Strong);
        Add("culture.invariant-to-current", "CultureInfo.InvariantCulture → CultureInfo.CurrentCulture", MutatorProfile.Strong);
        Add("culture.current-to-invariant", "CultureInfo.CurrentCulture → CultureInfo.InvariantCulture", MutatorProfile.Strong);
        Add("culture.remove-provider", "drop an IFormatProvider argument: x.ToString(c) → x.ToString()", MutatorProfile.Strong);
        Add("parallel.one-at-a-time", "Parallel.ForEach and Parallel.ForEachAsync run one item at a time", MutatorProfile.Strong);
        Add("argument.remove-optional", "drop an argument to an optional parameter: M(a, b) → M(a)", MutatorProfile.Strong);
        Add("return.default", "the returned value → the default of its type (0, false, None)", MutatorProfile.Strong);
        Add("return.empty-string", "a returned string → \"\"", MutatorProfile.Strong);
        Add("return.empty-collection", "a returned list, array, seq, set, map or .NET collection → an empty one", MutatorProfile.Strong);
        Add("exception.to-base", "raise (XException m) → raise (Exception m), invalidOp m → failwith m", MutatorProfile.Strong);
        return all;
    }

    private static string Group(string id) => id.Split('.')[0] switch
    {
        "arith" => "arithmetic",
        "rel" => "relational",
        "eq" => "equality",
        "logic" => "logical",
        "bit" => "bitwise",
        "bool" => "boolean",
        string other => other,
    };
}

/// <summary>One change of a function used by name.</summary>
/// <param name="Id">The mutator id.</param>
/// <param name="Code">The code that takes the function's place; <c>{M}</c> stands for the module prefix as written.</param>
/// <param name="Needs">What the use must satisfy for the change to compile.</param>
internal sealed record FunctionSwap(string Id, string Code, SwapNeeds Needs = SwapNeeds.Nothing)
{
    /// <summary>What a reader sees in the mutator list; null when an earlier entry describes the id.</summary>
    public string? Description { get; init; }
}

/// <summary>Conditions on the element type for a function swap to compile.</summary>
internal enum SwapNeeds
{
    /// <summary>Always compiles.</summary>
    Nothing,

    /// <summary>The first type argument is a number (<c>List.length</c> → <c>List.sum</c>).</summary>
    Number,

    /// <summary>The first type argument is a known type, not a type parameter, which would gain a constraint its callers do not expect.</summary>
    KnownType,
}

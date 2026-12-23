using System.Text.RegularExpressions;
using FSharp.Compiler.Symbols;
using FSharp.Compiler.Syntax;
using MutateNet.Core;
using Range = FSharp.Compiler.Text.Range;

namespace MutateNet.FSharp;

/// <summary>Functions, methods, constructors and named values, told apart by what the type checker says they are.</summary>
internal sealed partial class FSharpMutantFinder
{
    private static readonly HashSet<string> s_dateTypes = new(StringComparer.Ordinal)
    {
        "System.DateTime", "System.DateTimeOffset", "System.DateOnly", "System.TimeOnly", "System.TimeSpan",
    };

    private static readonly HashSet<string> s_addMethods = new(StringComparer.Ordinal)
    {
        "AddYears", "AddMonths", "AddDays", "AddHours", "AddMinutes", "AddSeconds", "AddMilliseconds", "AddMicroseconds", "AddTicks",
    };

    private static readonly HashSet<string> s_taskTypes = new(StringComparer.Ordinal) { "System.Threading.Tasks.Task", "System.Threading.Tasks.ValueTask" };

    private static readonly Dictionary<string, (string To, string Id)[]> s_comparisons = new(StringComparer.Ordinal)
    {
        ["Ordinal"] = [("OrdinalIgnoreCase", "comparison.ignore-case")],
        ["OrdinalIgnoreCase"] = [("Ordinal", "comparison.match-case")],
        ["CurrentCulture"] = [("CurrentCultureIgnoreCase", "comparison.ignore-case"), ("InvariantCulture", "comparison.culture-swap")],
        ["CurrentCultureIgnoreCase"] = [("CurrentCulture", "comparison.match-case"), ("InvariantCultureIgnoreCase", "comparison.culture-swap")],
        ["InvariantCulture"] = [("InvariantCultureIgnoreCase", "comparison.ignore-case"), ("CurrentCulture", "comparison.culture-swap")],
        ["InvariantCultureIgnoreCase"] = [("InvariantCulture", "comparison.match-case"), ("CurrentCultureIgnoreCase", "comparison.culture-swap")],
    };

    private static readonly Dictionary<(string Type, string Member), string> s_cultures = new()
    {
        [("CultureInfo", "InvariantCulture")] = "CurrentCulture",
        [("CultureInfo", "CurrentCulture")] = "InvariantCulture",
        [("CultureInfo", "CurrentUICulture")] = "InvariantCulture",
        [("NumberFormatInfo", "InvariantInfo")] = "CurrentInfo",
        [("NumberFormatInfo", "CurrentInfo")] = "InvariantInfo",
        [("DateTimeFormatInfo", "InvariantInfo")] = "CurrentInfo",
        [("DateTimeFormatInfo", "CurrentInfo")] = "InvariantInfo",
    };

    private void App(SynExpr.App app, bool once)
    {
        if (app.isInfix)
        {
            return; // the left half of a binary operator: "a +"
        }

        if (app.funcExpr is SynExpr.App { isInfix: true } inner && OperatorName(inner.funcExpr) is { } name)
        {
            if (!_skipped.Contains(app))
            {
                BinaryOperator(app, name, inner.argExpr, app.argExpr, inner.funcExpr.Range, once);
            }

            _skipped.Add(inner.funcExpr);
        }
        else if (OperatorName(app.funcExpr) is { } prefix)
        {
            PrefixOperator(app, prefix, once);
        }
        else if (app.funcExpr is SynExpr.Ident { ident.idText: "not" })
        {
            Add(app.Range, "logic.remove-not", $"({Text(app.argExpr.Range)})", Text(app.argExpr.Range), once);
        }

        if (app.argExpr is SynExpr.ComputationExpr && LastName(app.funcExpr) is { } builder)
        {
            _builders[app.argExpr] = builder;
        }

        if (TakesFormat(app.funcExpr))
        {
            _skipped.Add(app.argExpr); // a format string must stay a literal
        }

        if (app.flag == ExprAtomicFlag.Atomic)
        {
            // f(name = value) passes a named argument; xs[0] indexes. Neither is an expression to mutate.
            NamedArguments(app.argExpr);
            if (app.argExpr is SynExpr.ArrayOrListComputed or SynExpr.ArrayOrList)
            {
                _skipped.Add(app.argExpr);
            }
        }

        Throw(app, once);
        if (LastIdent(app.funcExpr) is { } called)
        {
            Call(app, called, once);
        }
    }

    /// <summary>True for <c>printfn</c>, <c>fprintfn writer</c> and the like: the next argument is the format string.</summary>
    private static bool TakesFormat(SynExpr function)
    {
        int given = 0;
        while (function is SynExpr.App { isInfix: false } app)
        {
            function = app.funcExpr;
            given++;
        }

        return LastName(function) is { } name && s_formatFunctions.TryGetValue(name, out int position) && position == given;
    }

    /// <summary>A name used as a value or called: a function that has a counterpart, or a well-known static value.</summary>
    private void Name(SynExpr expression, Range name, bool once)
    {
        if (_skipped.Contains(expression) || _symbols.Function(name) is not { } use
            || !FSharpSwaps.Functions.TryGetValue(use.FullName, out FunctionSwap[]? swaps))
        {
            return;
        }

        // Everything before the last name: "List." or "".
        string prefix = Text(Span(expression.Range).Start, Span(name).Start);
        FSharpType? element = use.TypeArgument(0);
        foreach (FunctionSwap swap in swaps)
        {
            bool fits = swap.Needs switch
            {
                SwapNeeds.Number => FSharpTypes.IsNumber(element),
                SwapNeeds.KnownType => element is { IsGenericParameter: false },
                _ => true,
            };
            if (fits)
            {
                Add(expression.Range, swap.Id, swap.Code.Replace("{M}", prefix, StringComparison.Ordinal), null, once);
            }
        }
    }

    private void LongName(SynExpr.LongIdent expression, bool once)
    {
        if (_skipped.Contains(expression) || expression.isOptional)
        {
            return;
        }

        Ident[] names = [.. expression.longDotId.LongIdent];
        Ident last = names[^1];
        string text = Text(expression.Range);
        if (names is [.., { idText: "Checked" }, _])
        {
            // Checked.int x → int x, Checked.(+) → (+)
            Add(expression.Range, "checked.remove", text[(text.LastIndexOf("Checked.", StringComparison.Ordinal) + "Checked.".Length)..], null, once);
            return;
        }

        if (names is [.., { idText: "String" }, { idText: "Empty" }])
        {
            Add(expression.Range, "string.empty-field-to-filled", $"\"{FSharpMutators.FillText}\"", null, once);
        }

        if (names is [.., { idText: "StringComparison" or "StringComparer" }, _] && s_comparisons.TryGetValue(last.idText, out (string To, string Id)[]? comparisons))
        {
            foreach ((string to, string id) in comparisons)
            {
                Add(expression.Range, id, Edited(expression.Range, last.idRange, to), null, once);
            }
        }

        for (int i = 1; i < names.Length; i++)
        {
            if (s_cultures.TryGetValue((names[i - 1].idText, names[i].idText), out string? culture))
            {
                string id = names[i].idText.StartsWith("Invariant", StringComparison.Ordinal) ? "culture.invariant-to-current" : "culture.current-to-invariant";
                Add(expression.Range, id, Edited(expression.Range, names[i].idRange, culture), null, once);
            }
        }

        Name(expression, last.idRange, once);
    }

    /// <summary>A method or constructor call: <c>receiver.Name(arguments)</c>.</summary>
    private void Call(SynExpr.App app, Ident called, bool once)
    {
        if (called.idText == "ConfigureAwait")
        {
            ConfigureAwait(app, called, once);
            return;
        }

        if (_symbols.Function(called.idRange) is not { } use)
        {
            return;
        }

        if (use.Member.IsConstructor)
        {
            Construction(app, app.funcExpr.Range, app.argExpr, once);
            return;
        }

        if (!use.Member.IsMember)
        {
            return;
        }

        if (use.Parameters.Any(p => FSharpTypes.Name(FSharpTypes.Strip(p.Type)) == "System.Linq.Expressions.Expression"))
        {
            // The lambda becomes an expression tree: the switch would be part of the query.
            foreach (SynExpr argument in Arguments(app.argExpr))
            {
                _expressionTrees.Add(argument);
            }
        }

        IReadOnlyList<SynExpr> arguments = Arguments(app.argExpr);
        RegexPattern(use, arguments, once);
        MethodSwaps(app, called, use, arguments, once);
        StringMethods(app, called, use, arguments, once);
        DateMethods(app, called, use, arguments, once);
        RemovedArguments(app, use, app.argExpr, arguments, once);
    }

    private void MethodSwaps(SynExpr.App app, Ident called, FSharpFunctionUse use, IReadOnlyList<SynExpr> arguments, bool once)
    {
        if (!FSharpSwaps.Methods.TryGetValue(use.FullName, out (string Id, string From, string To)[]? swaps))
        {
            return;
        }

        foreach ((string id, string from, string to) in swaps)
        {
            if (Compiles(use, from, to, arguments))
            {
                string code = Edited(app.Range, called.idRange, to);
                if (to == "AsEnumerable" && arguments.Count > 0)
                {
                    continue; // Distinct(comparer): AsEnumerable takes nothing
                }

                Add(app.Range, id, code, null, once);
            }
        }
    }

    /// <summary>The swaps whose overloads differ: those the call's arguments or element type rule out.</summary>
    private static bool Compiles(FSharpFunctionUse use, string from, string to, IReadOnlyList<SynExpr> arguments)
    {
        FSharpType? element = use.TypeArgument(0);
        return (from, to) switch
        {
            ("Any", "All") => arguments.Count == 1,
            ("Log", "Exp") => arguments.Count == 1,
            ("Log", "Pow") => arguments.Count == 2,
            ("Pow", "Log") => FSharpTypes.Name(FSharpTypes.Strip(use.Member.ReturnParameter.Type)) is "System.Double" or "System.Single",
            ("Count", "Sum") => arguments.Count == 0 && FSharpTypes.IsNumber(element),
            // The average of ints is a double, their minimum an int.
            ("Average", "Min") => FSharpTypes.Name(FSharpTypes.Strip(use.Member.ReturnParameter.Type)) is "System.Decimal" or "System.Single",
            ("UnionBy", _) or ("IntersectBy", _) => FSharpTypes.Name(element) is { Length: > 0 } name && name == FSharpTypes.Name(use.TypeArgument(1)),
            ("FirstOrDefault", "First") or ("LastOrDefault", "Last") or ("SingleOrDefault", "Single") =>
                arguments.Count == 0 || (arguments.Count == 1 && use.Parameters is [var only] && FSharpTypes.Name(FSharpTypes.Strip(only.Type)) is "System.Func" or "System.Linq.Expressions.Expression"),
            _ => true,
        };
    }

    private void StringMethods(SynExpr.App app, Ident called, FSharpFunctionUse use, IReadOnlyList<SynExpr> arguments, bool once)
    {
        switch (use.FullName)
        {
            case "System.String.IsNullOrEmpty" or "System.String.IsNullOrWhiteSpace" when arguments.Count == 1:
                string value = $"({Text(arguments[0].Range)})";
                Add(app.Range, "string.isnullor-to-null-check", $"isNull {value}", null, once);
                if (use.FullName.EndsWith("Empty", StringComparison.Ordinal))
                {
                    Add(app.Range, "string.isnullorempty-to-empty-check", $"{value} = \"\"", null, once);
                }
                else
                {
                    Add(app.Range, "string.isnullorwhitespace-to-isnullorempty", Edited(app.Range, called.idRange, "IsNullOrEmpty"), null, once);
                    Add(app.Range, "string.isnullorwhitespace-to-blank-check", $"not (isNull {value}) && {value}.Trim() = \"\"", null, once);
                }

                break;
            case "System.String.Trim":
                Add(app.Range, "string.trim-to-empty", "\"\"", null, once);
                break;
            case "System.String.Substring":
                Add(app.Range, "string.substring-to-empty", "\"\"", null, once);
                break;
            case "System.Linq.Enumerable.ElementAt" or "System.Linq.Enumerable.ElementAtOrDefault" when FSharpTypes.Name(use.TypeArgument(0)) == "System.Char":
                Add(app.Range, "string.elementat-to-nul", "'\\000'", null, once);
                break;
        }
    }

    private void DateMethods(SynExpr.App app, Ident called, FSharpFunctionUse use, IReadOnlyList<SynExpr> arguments, bool once)
    {
        int dot = use.FullName.LastIndexOf('.');
        if (dot < 0 || arguments.Count != 1 || !s_dateTypes.Contains(use.FullName[..dot]))
        {
            return;
        }

        switch (called.idText)
        {
            case "Add":
                Add(app.Range, "time.add-to-subtract", Edited(app.Range, called.idRange, "Subtract"), null, once);
                break;
            case "Subtract" when FSharpTypes.Name(FSharpTypes.Strip(use.Member.ReturnParameter.Type)) == use.FullName[..dot]:
                // A date minus a date is a TimeSpan, and has no sum.
                Add(app.Range, "time.subtract-to-add", Edited(app.Range, called.idRange, "Add"), null, once);
                break;
            case var name when s_addMethods.Contains(name):
                string text = Text(arguments[0].Range);
                Add(app.Range, "time.add-negate", $"{Text(app.funcExpr.Range)}(-({text}))", $"{Text(app.funcExpr.Range)}(-{text})", once);
                break;
        }
    }

    /// <summary>
    /// <c>ConfigureAwait</c>, as in the C# module: the flag itself is never flipped, because what that does depends on
    /// the test host and on timing. A runtime helper settles both.
    /// </summary>
    private void ConfigureAwait(SynExpr.App app, Ident called, bool once)
    {
        if (Arguments(app.argExpr) is not [SynExpr.Const { constant: SynConst.Bool flag } argument])
        {
            return;
        }

        _skipped.Add(argument);
        if (_symbols.Function(called.idRange) is not { } use || use.Member.DeclaringEntity?.Value.TryFullName?.Value.Split('`')[0] is not { } type || !s_taskTypes.Contains(type))
        {
            return;
        }

        string callee = Text(app.funcExpr.Range);
        string receiver = callee[..callee.LastIndexOf('.')].TrimEnd();
        (string id, string helper) = flag.Item
            ? ("async.configure-await-release", "ResumeOffCapturedContext")
            : ("async.configure-await-capture", "ResumeOnCapturedContext");
        Add(app.Range, id, $"global.MutateNet.Runtime.MutantAwait.{helper}({receiver})", null, once);
    }

    /// <summary>A constructor call: <c>T(arguments)</c> or <c>new T(arguments)</c>.</summary>
    private void Construction(SynExpr call, Range type, SynExpr argument, bool once)
    {
        if (_symbols.Function(type) is not { Member.IsConstructor: true } use)
        {
            return;
        }

        IReadOnlyList<SynExpr> arguments = Arguments(argument);
        RegexPattern(use, arguments, once);
        SynExpr[] kept = [.. arguments.Where(a => NamedArgument(a) is not { } name || !_symbols.IsProperty(name.idRange))];
        if (kept.Length < arguments.Count)
        {
            Add(call.Range, "initializer.object-to-empty", WithArguments(call, argument, kept), null, once);
        }

        RemovedArguments(call, use, argument, arguments, once);
    }

    /// <summary>Drops an argument the call can do without: a format provider, or one that binds to an optional parameter.</summary>
    private void RemovedArguments(SynExpr call, FSharpFunctionUse use, SynExpr argument, IReadOnlyList<SynExpr> arguments, bool once)
    {
        if (arguments.Count == 0 || argument is not (SynExpr.Paren or SynExpr.Const) || !IsOneLine(argument.Range))
        {
            return;
        }

        IList<FSharpParameter> parameters = use.Parameters;
        int lastPositional = arguments.TakeWhile(a => NamedArgument(a) is null).Count() - 1;
        for (int i = 0; i < arguments.Count; i++)
        {
            string? name = NamedArgument(arguments[i])?.idText;
            int index = name is null ? i : IndexOf(parameters, name);
            if (index < 0 || index >= parameters.Count || (name is null && i > lastPositional))
            {
                continue;
            }

            FSharpParameter parameter = parameters[index];
            SynExpr[] kept = [.. arguments.Where((_, other) => other != i)];
            if (FSharpTypes.Name(FSharpTypes.Strip(parameter.Type)) is "System.IFormatProvider")
            {
                if (use.HasOverloadWithout(index))
                {
                    Add(call.Range, "culture.remove-provider", WithArguments(call, argument, kept), null, once);
                }
            }
            else if (parameter.IsOptionalArg && (name is not null || i == lastPositional)
                && !IsLikelyDefault(arguments[i]) && !use.HasOverloadWithout(index))
            {
                Add(call.Range, "argument.remove-optional", WithArguments(call, argument, kept), null, once);
            }
        }
    }

    private static int IndexOf(IList<FSharpParameter> parameters, string name)
    {
        for (int i = 0; i < parameters.Count; i++)
        {
            if (parameters[i].Name?.Value == name)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The checker does not tell a parameter's default, so an argument that is most likely it is left alone.</summary>
    private static bool IsLikelyDefault(SynExpr argument) =>
        (NamedArgument(argument) is null ? argument : ((SynExpr.App)argument).argExpr) switch
        {
            SynExpr.Null => true,
            SynExpr.Const { constant: SynConst.Bool { Item: false } } => true,
            SynExpr.Const constant => NumberLiteral.Of(constant.constant) is { Value: 0 },
            SynExpr.Ident { ident.idText: "None" } => true,
            _ => false,
        };

    private string WithArguments(SynExpr call, SynExpr argument, IEnumerable<SynExpr> arguments) =>
        $"{Text(Span(call.Range).Start, Span(argument.Range).Start).TrimEnd()}({string.Join(", ", arguments.Select(a => Text(a.Range)))})";

    /// <summary>The pattern of a <see cref="Regex"/> constructor or static method, mutated by the engine C# uses too.</summary>
    private void RegexPattern(FSharpFunctionUse use, IReadOnlyList<SynExpr> arguments, bool once)
    {
        if (!use.FullName.StartsWith("System.Text.RegularExpressions.Regex", StringComparison.Ordinal))
        {
            return;
        }

        IList<FSharpParameter> parameters = use.Parameters;
        SynExpr? pattern = null;
        RegexOptions options = RegexOptions.None;
        for (int i = 0; i < arguments.Count; i++)
        {
            string? name = NamedArgument(arguments[i])?.idText;
            SynExpr value = name is null ? arguments[i] : ((SynExpr.App)arguments[i]).argExpr;
            switch (name ?? (i < parameters.Count ? parameters[i].Name?.Value : null))
            {
                case "pattern":
                    pattern = value;
                    break;
                case "options":
                    if (Options(value) is not { } known)
                    {
                        return; // options only known at run time, possibly free-spacing
                    }

                    options = known;
                    break;
            }
        }

        if (pattern is not SynExpr.Const { constant: SynConst.String { text: var text } } || _inHole)
        {
            return;
        }

        foreach (RegexPatternMutations.Mutation mutation in RegexPatternMutations.Mutate(text, options))
        {
            Add(pattern.Range, mutation.Descriptor.Id, $"@\"{mutation.Pattern.Replace("\"", "\"\"", StringComparison.Ordinal)}\"", null, once, description: mutation.Description);
        }
    }

    /// <summary>The value of <c>RegexOptions.A ||| RegexOptions.B</c>, or null for anything else.</summary>
    private static RegexOptions? Options(SynExpr expression) => Unparenthesize(expression) switch
    {
        SynExpr.LongIdent { longDotId.LongIdent: var names } when LastIdent(names) is { } name && Enum.TryParse(name.idText, out RegexOptions option) => option,
        SynExpr.App { funcExpr: SynExpr.App { isInfix: true } inner } app when OperatorName(inner.funcExpr) == "op_BitwiseOr"
            && Options(inner.argExpr) is { } left && Options(app.argExpr) is { } right => left | right,
        _ => null,
    };

    /// <summary>
    /// <c>raise (XException message)</c> → <c>raise (Exception message)</c>, and <c>invalidOp</c>, <c>invalidArg</c> and
    /// <c>nullArg</c>, which throw a specific exception, → <c>failwith</c>.
    /// </summary>
    private void Throw(SynExpr.App app, bool once)
    {
        switch (app.funcExpr)
        {
            case SynExpr.Ident { ident.idText: "raise" } when Created(Unparenthesize(app.argExpr)) is { } created:
                if (created.Type == "Exception" || !created.Type.EndsWith("Exception", StringComparison.Ordinal))
                {
                    return;
                }

                string message = created.Arguments is [var first, ..] && NamedArgument(first) is null && (IsStringy(first) || IsStringValue(first)) ? Text(first.Range) : "";
                Add(app.Range, "exception.to-base", $"raise (System.Exception({message}))", null, once);
                break;
            case SynExpr.Ident { ident.idText: "invalidOp" or "nullArg" }:
                Add(app.Range, "exception.to-base", $"failwith {Text(app.argExpr.Range)}", null, once);
                break;
            case SynExpr.App { isInfix: false, funcExpr: SynExpr.Ident { ident.idText: "invalidArg" } }:
                Add(app.Range, "exception.to-base", $"failwith {Text(app.argExpr.Range)}", null, once);
                break;
        }
    }

    private bool IsStringValue(SynExpr expression) =>
        LastIdent(expression) is { } name && _symbols.Function(name.idRange) is { } use && !use.Member.IsConstructor && FSharpTypes.IsString(use.ReturnType(0));

    private static (string Type, IReadOnlyList<SynExpr> Arguments)? Created(SynExpr expression) => expression switch
    {
        SynExpr.App { isInfix: false } app when LastName(app.funcExpr) is { } name => (name, Arguments(app.argExpr)),
        SynExpr.New { targetType: SynType.LongIdent type } created when LastIdent(type.longDotId.LongIdent) is { } name => (name.idText, Arguments(created.expr)),
        _ => null,
    };
}

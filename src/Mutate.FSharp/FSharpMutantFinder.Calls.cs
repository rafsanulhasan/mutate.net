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

    private const string ParallelRuntime = "global.MutateNet.Runtime.MutantParallel.";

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
        IgnoreCall(app);
        if (app.funcExpr is SynExpr.App { isInfix: true } inner && OperatorName(inner.funcExpr) is { } name)
        {
            if (name == "op_PipeRight" && LastIdent(app.argExpr) is { } piped)
            {
                // tasks |> Task.WhenAll
                When(app, app.argExpr, piped, once);
            }

            if (!_skipped.Contains(app))
            {
                BinaryOperator(app, name, inner.argExpr, app.argExpr, inner.funcExpr.Range, once);
            }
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
            // f(name = value) passes a named argument; the brackets of xs[0] index. Neither is an expression to mutate.
            NamedArguments(app.argExpr);
            _skipped.Add(app.argExpr);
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
        (SynExpr called, int given) = Applied(function);
        return LastName(called) is { } name && s_formatFunctions.TryGetValue(name, out int position) && position == given;
    }

    /// <summary>The function in <c>f a b</c>, and how many arguments it is given.</summary>
    private static (SynExpr Function, int Arguments) Applied(SynExpr expression)
    {
        int arguments = 0;
        while (expression is SynExpr.App { isInfix: false } app)
        {
            expression = app.funcExpr;
            arguments++;
        }

        return (expression, arguments);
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
        Ident[] names = [.. expression.longDotId.LongIdent];
        Ident last = names[^1];
        if (names is [.., { idText: "Checked" } module, _])
        {
            // Checked.int x → int x, Checked.(+) → (+)
            Add(expression.Range, "checked.remove", Text(Span(module.idRange).End + 1, Span(expression.Range).End), null, once);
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
        }

        if (_symbols.Function(called.idRange) is not { } use)
        {
            return;
        }

        if (use.Member.IsConstructor)
        {
            Construction(app, app.funcExpr.Range, app.argExpr, once);
        }
        else if (use.Member.IsMember)
        {
            Method(app, called, use, once);
        }
    }

    private void Method(SynExpr.App app, Ident called, FSharpFunctionUse use, bool once)
    {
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
        Reactive(app, called, use, arguments, once);
        StringMethods(app, called, use, arguments, once);
        DateMethods(app, called, use, arguments, once);
        RemovedArguments(app, use, app.argExpr, arguments, once);
        When(app, app.funcExpr, called, once);
        ParallelLoop(app, use, arguments, once);
    }

    /// <summary>
    /// <c>Task.WhenAll</c> ↔ <c>Task.WhenAny</c>, called or piped into, through runtime helpers with the type of the original:
    /// see the C# module's ParallelTaskMutator.
    /// </summary>
    private void When(SynExpr.App call, SynExpr function, Ident called, bool once)
    {
        if (called.idText is not ("WhenAll" or "WhenAny") || !IsOneLine(function.Range)
            || _symbols.Function(called.idRange) is not { FullName: "System.Threading.Tasks.Task.WhenAll" or "System.Threading.Tasks.Task.WhenAny" })
        {
            return;
        }

        (string id, string helper, string other) = called.idText == "WhenAll"
            ? (LeftoverTasks.WhenAllToWhenAny, "WhenFirst", "WhenAny")
            : ("async.whenany-to-whenall", "WhenLast", "WhenAll");
        Add(call.Range, id, Edited(call.Range, function.Range, ParallelRuntime + helper), Edited(call.Range, called.idRange, other), once);
    }

    /// <summary><c>Parallel.ForEach</c> and <c>Parallel.ForEachAsync</c>: only the first item, one item at a time, failures lost.</summary>
    private void ParallelLoop(SynExpr.App app, FSharpFunctionUse use, IReadOnlyList<SynExpr> arguments, bool once)
    {
        if (use.FullName is not ("System.Threading.Tasks.Parallel.ForEach" or "System.Threading.Tasks.Parallel.ForEachAsync")
            || arguments.Count < 2 || arguments.Any(a => NamedArgument(a) is not null))
        {
            return;
        }

        Range source = arguments[0].Range, second = arguments[1].Range;
        // A Partitioner has no first item to take.
        string? first = FSharpTypes.Name(FSharpTypes.Strip(use.Parameters[0].Type)) switch
        {
            "System.Collections.Generic.IEnumerable" => "FirstItem",
            "System.Collections.Generic.IAsyncEnumerable" => "FirstItemAsync",
            _ => null,
        };
        if (first is not null && IsOneLine(source))
        {
            Add(app.Range, "parallel.first-item-only", Edited(app.Range, source, $"{ParallelRuntime}{first}({Text(source)})"),
                Edited(app.Range, source, $"Seq.truncate 1 ({Text(source)})"), once);
        }

        const string Shown = "ParallelOptions(MaxDegreeOfParallelism = 1)";
        string? helper = FSharpTypes.Name(FSharpTypes.Strip(use.Parameters[1].Type)) switch
        {
            "System.Threading.Tasks.ParallelOptions" => "OneAtATime",
            "System.Threading.CancellationToken" => "OneAtATimeUntil",
            _ => null,
        };
        if (helper is null)
        {
            string body = Text(second);
            Add(app.Range, "parallel.one-at-a-time", Edited(app.Range, second, $"{ParallelRuntime}OneAtATimeUntil(System.Threading.CancellationToken.None), {body}"),
                Edited(app.Range, second, $"{Shown}, {body}"), once);
        }
        else if (IsOneLine(second))
        {
            Add(app.Range, "parallel.one-at-a-time", Edited(app.Range, second, $"{ParallelRuntime}{helper}({Text(second)})"), Edited(app.Range, second, Shown), once);
        }

        if (use.FullName.EndsWith("Async", StringComparison.Ordinal))
        {
            // Piped, so that the lines of the loop stay where they are.
            string loop = Text(app.Range);
            Add(app.Range, "parallel.ignore-failures", $"{loop} |> {ParallelRuntime}IgnoreFailures", $"{loop} (* exceptions ignored *)", once);
        }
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
                Add(app.Range, id, Edited(app.Range, called.idRange, to), null, once);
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
            (_, "AsEnumerable") => arguments.Count == 0, // it takes no comparer, as Distinct does
            ("Log", "Exp") => arguments.Count == 1,
            ("Log", "Pow") => arguments.Count == 2,
            ("Pow", "Log") => FSharpTypes.Name(FSharpTypes.Strip(use.Member.ReturnParameter.Type)) is "System.Double" or "System.Single",
            ("Count", "Sum") => arguments.Count == 0 && FSharpTypes.IsNumber(element),
            // The average of ints is a double, their minimum an int.
            ("Average", "Min") => FSharpTypes.Name(FSharpTypes.Strip(use.Member.ReturnParameter.Type)) is "System.Decimal" or "System.Single",
            ("UnionBy", _) or ("IntersectBy", _) => FSharpTypes.Name(element) is { } name && name == FSharpTypes.Name(use.TypeArgument(1)),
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
        string type = use.FullName[..Math.Max(0, use.FullName.LastIndexOf('.'))];
        if (arguments.Count != 1 || !s_dateTypes.Contains(type))
        {
            return;
        }

        switch (called.idText)
        {
            case "Add":
                Add(app.Range, "time.add-to-subtract", Edited(app.Range, called.idRange, "Subtract"), null, once);
                break;
            case "Subtract" when FSharpTypes.Name(FSharpTypes.Strip(use.Member.ReturnParameter.Type)) == type:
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
        if (argument is not (SynExpr.Paren or SynExpr.Const) || !IsOneLine(argument.Range))
        {
            return;
        }

        IReadOnlyList<FSharpParameter> parameters = use.Parameters;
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

    private static int IndexOf(IReadOnlyList<FSharpParameter> parameters, string name)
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

        SynExpr? pattern = null;
        RegexOptions options = RegexOptions.None;
        foreach ((SynExpr argument, FSharpParameter parameter) in arguments.Zip(use.Parameters))
        {
            string? name = NamedArgument(argument)?.idText;
            SynExpr value = name is null ? argument : ((SynExpr.App)argument).argExpr;
            switch (name ?? parameter.Name?.Value)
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

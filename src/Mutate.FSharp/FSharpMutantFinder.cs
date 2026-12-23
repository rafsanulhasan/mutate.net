using System.Collections;
using System.Reflection;
using FSharp.Compiler.Symbols;
using FSharp.Compiler.Syntax;
using Microsoft.FSharp.Collections;
using Microsoft.FSharp.Core;
using Range = FSharp.Compiler.Text.Range;

namespace MutateNet.FSharp;

/// <summary>How a mutant's switch is written.</summary>
internal enum FSharpPlacement
{
    /// <summary><c>(if ... then mutated else original)</c>, an expression.</summary>
    Expression,

    /// <summary>
    /// The same without the parentheses: a statement of a computation expression, where <c>do!</c>, <c>yield</c> and
    /// <c>return</c> may not stand in parentheses.
    /// </summary>
    Statement,

    /// <summary><c> when not (...)</c> after a match arm's pattern, so the arm never matches while the mutant is active.</summary>
    Guard,
}

/// <summary>
/// One change found in an F# file. <see cref="Start"/> and <see cref="End"/> are character offsets of the
/// original expression; <see cref="Code"/> is what stands in its place while the mutant is active (operands in
/// parentheses, so precedence cannot change), and <see cref="Replacement"/> is the same change as a reader would
/// write it, for the reports.
/// </summary>
internal sealed record FSharpCandidate(int Start, int End, string MutatorId, string Description, string Code, string Replacement, bool RunsOncePerProcess)
{
    /// <summary>How the switch is written.</summary>
    public FSharpPlacement Placement { get; init; }

    /// <summary>What the reports show as the original, when it is more than the expression that is switched (a match arm).</summary>
    public (int Start, int End)? Shown { get; init; }
}

/// <summary>
/// Finds mutants in one parsed F# file by walking the untyped syntax tree, with <see cref="FSharpSymbols"/> to say what
/// the names mean. An expression over several lines is mutated when all its lines start at or right of its first
/// column: the schema can then move it as a block (see <see cref="FSharpSchemata"/>). Some changes may still not
/// type-check; the build finds those and leaves them out.
/// </summary>
internal sealed partial class FSharpMutantFinder
{
    /// <summary>The functions that take a format string, with how many arguments come before it.</summary>
    private static readonly Dictionary<string, int> s_formatFunctions = new(StringComparer.Ordinal)
    {
        ["printf"] = 0, ["printfn"] = 0, ["sprintf"] = 0, ["eprintf"] = 0, ["eprintfn"] = 0, ["failwithf"] = 0,
        ["fprintf"] = 1, ["fprintfn"] = 1, ["bprintf"] = 1, ["kprintf"] = 1, ["ksprintf"] = 1,
        ["kbprintf"] = 2, ["kfprintf"] = 2,
    };

    private static readonly HashSet<string> s_stringFunctions = new(StringComparer.Ordinal) { "string", "sprintf", "nameof" };

    private static readonly Dictionary<Type, PropertyInfo[]> s_children = [];

    private readonly string _text;
    private readonly int[] _lineStarts;
    private readonly Func<string, bool> _enabled;
    private readonly FSharpSymbols _symbols;
    private readonly List<FSharpCandidate> _found = [];
    private readonly HashSet<object> _skipped = new(ReferenceEqualityComparer.Instance);

    /// <summary>Line ranges (1-based, inclusive) of string literals that span lines: text that must not be moved.</summary>
    private readonly List<(int First, int Last)> _multiLineStrings = [];

    /// <summary>The computation expression whose statements are being walked, or null in plain code.</summary>
    private string? _computation;

    /// <summary>The builder in front of each computation expression's braces (<c>task</c>, <c>seq</c>).</summary>
    private readonly Dictionary<object, string> _builders = new(ReferenceEqualityComparer.Instance);

    /// <summary>Arguments the compiler turns into expression trees: nothing in them can be switched at run time.</summary>
    private readonly HashSet<object> _expressionTrees = new(ReferenceEqualityComparer.Instance);

    /// <summary>True inside a hole of a <c>$"..."</c> string, where no other string literal may stand.</summary>
    private bool _inHole;

    private FSharpMutantFinder(string text, FSharpSymbols symbols, Func<string, bool> enabled)
    {
        _text = text;
        _lineStarts = LineStarts(text);
        _symbols = symbols;
        _enabled = enabled;
    }

    /// <summary>The mutants of a parsed file, in the order they appear.</summary>
    public static List<FSharpCandidate> Find(ParsedInput tree, string text, FSharpSymbols symbols, Func<string, bool> enabled)
    {
        var finder = new FSharpMutantFinder(text, symbols, enabled);
        if (tree is ParsedInput.ImplFile file)
        {
            foreach (SynModuleOrNamespace module in file.Item.contents)
            {
                finder.Declarations(module.decls);
            }
        }

        // The same expression can be reached twice (a desugared copy); keep one of each change.
        return [.. finder._found
            .Where(c => !finder.MovesString(c))
            .DistinctBy(c => (c.Start, c.End, c.MutatorId, c.Code))
            .OrderBy(c => c.Start).ThenByDescending(c => c.End)];
    }

    /// <summary>Offsets where each line starts.</summary>
    internal static int[] LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        return [.. starts];
    }

    private void Declarations(FSharpList<SynModuleDecl> declarations)
    {
        foreach (SynModuleDecl declaration in declarations)
        {
            switch (declaration)
            {
                case SynModuleDecl.Let let:
                    foreach (SynBinding binding in let.bindings)
                    {
                        // A module value (no parameters) is computed once, when the module initializes.
                        Binding(binding, once: binding.valData.SynValInfo.CurriedArgInfos.IsEmpty);
                    }

                    break;
                case SynModuleDecl.NestedModule nested:
                    Declarations(nested.decls);
                    break;
                case SynModuleDecl.Expr expr:
                    Expression(expr.expr, once: true, unit: true);
                    break;
                default:
                    Walk(declaration, once: false);
                    break;
            }
        }
    }

    private void Binding(SynBinding binding, bool once)
    {
        // inline code is copied into its callers, test assemblies included, so its mutants never run there.
        // A [<Literal>] must stay a constant.
        if (binding.isInline || binding.attributes.Any(list => list.Attributes.Any(IsLiteralAttribute)))
        {
            return;
        }

        (string? computation, bool inHole) = (_computation, _inHole);
        (_computation, _inHole) = (null, false);
        FSharpType? returned = FunctionBody(binding, once);
        Expression(binding.expr, once, unit: FSharpTypes.IsUnit(returned));
        (_computation, _inHole) = (computation, inHole);
    }

    private static bool IsLiteralAttribute(SynAttribute attribute) =>
        LastIdent(attribute.TypeName.LongIdent)?.idText is "Literal" or "LiteralAttribute";

    private static Ident? LastIdent(FSharpList<Ident> idents) => idents.IsEmpty ? null : idents[idents.Length - 1];

    /// <summary>
    /// Finds the mutants of an expression and what is inside it. <paramref name="unit"/> says that it stands where a
    /// statement does: its value is unit, so it can be removed.
    /// </summary>
    private void Expression(SynExpr expression, bool once, bool unit = false)
    {
        if (_expressionTrees.Contains(expression))
        {
            return;
        }

        switch (expression)
        {
            case SynExpr.Quote:
                return; // data, not code
            case SynExpr.InterpolatedString interpolated:
                InterpolatedString(interpolated, once);
                return;
            case SynExpr.Lambda lambda:
                // The parser keeps the lambda as written in parsedData; the body is a desugared copy.
                InPlainCode(() => Expression(lambda.parsedData is { } parsed ? parsed.Value.Item2 : lambda.body, once: false));
                return;
            case SynExpr.MatchLambda matchLambda:
                InPlainCode(() => Clauses(matchLambda, matchLambda.matchClauses, once: false, unit: false));
                return;
            case SynExpr.Match match:
                InPlainCode(() => Expression(match.expr, once));
                Clauses(match, match.clauses, once, unit);
                return;
            case SynExpr.MatchBang match:
                InPlainCode(() => Expression(match.expr, once));
                Clauses(match, match.clauses, once, unit);
                return;
            case SynExpr.TryWith tryWith:
                Expression(tryWith.tryExpr, once, unit);
                foreach (SynMatchClause clause in tryWith.withCases)
                {
                    if (clause.whenExpr is { } filter)
                    {
                        InPlainCode(() => Expression(filter.Value, once));
                    }

                    Expression(clause.resultExpr, once, unit);
                }

                return;
            case SynExpr.TryFinally tryFinally:
                Expression(tryFinally.tryExpr, once, unit);
                InnerBlock(tryFinally.finallyExpr, once);
                Expression(tryFinally.finallyExpr, once, unit: true);
                return;
            case SynExpr.Sequential sequential:
                Expression(sequential.expr1, once, unit: true);
                Expression(sequential.expr2, once, unit);
                return;
            case SynExpr.IfThenElse ifThenElse:
                Condition(ifThenElse.ifExpr, once);
                InPlainCode(() => Expression(ifThenElse.ifExpr, once));
                bool statement = unit || ifThenElse.elseExpr is null;
                if (statement)
                {
                    InnerBlock(ifThenElse.thenExpr, once);
                }

                Expression(ifThenElse.thenExpr, once, statement);
                if (ifThenElse.elseExpr is { } other)
                {
                    if (unit && other.Value is not SynExpr.IfThenElse)
                    {
                        InnerBlock(other.Value, once);
                    }

                    Expression(other.Value, once, unit);
                }

                return;
            case SynExpr.While loop:
                Condition(loop.whileExpr, once);
                InPlainCode(() => Expression(loop.whileExpr, once));
                InnerBlock(loop.doExpr, once);
                Expression(loop.doExpr, once, unit: true);
                return;
            case SynExpr.For loop:
                InPlainCode(() => Expression(loop.identBody, once));
                InPlainCode(() => Expression(loop.toBody, once));
                InnerBlock(loop.doBody, once);
                Expression(loop.doBody, once, unit: true);
                return;
            case SynExpr.ForEach loop:
                InPlainCode(() => Expression(loop.enumExpr, once));
                InnerBlock(loop.bodyExpr, once);
                Expression(loop.bodyExpr, once, unit: true);
                return;
            case SynExpr.Do statementBlock:
                Expression(statementBlock.expr, once, unit: true);
                return;
            case SynExpr.LetOrUse letOrUse:
                foreach (SynBinding binding in letOrUse.Item.Bindings)
                {
                    Binding(binding, once: once && binding.valData.SynValInfo.CurriedArgInfos.IsEmpty);
                }

                Expression(letOrUse.Item.Body, once, unit);
                return;
            case SynExpr.ArrayOrListComputed collection:
                Collection(collection, collection.isArray, isEmpty: false, once);
                InComputation(collection.isArray ? "array" : "list", () => Expression(collection.expr, once));
                return;
            case SynExpr.ArrayOrList collection:
                Collection(collection, collection.isArray, collection.exprs.IsEmpty, once);
                InPlainCode(() => Walk(expression, once));
                return;
            case SynExpr.ComputationExpr computation:
                // The builder in front of the braces names it: see App.
                string kind = _builders.GetValueOrDefault(computation, "");
                if (kind != "query")
                {
                    // query { } becomes an expression tree: the switch would be part of the query.
                    InComputation(kind, () => Expression(computation.expr, once, unit: kind is not "seq"));
                }

                return;
            case SynExpr.YieldOrReturn or SynExpr.YieldOrReturnFrom or SynExpr.DoBang:
                Statement(expression, once);
                InPlainCode(() => Walk(expression, once));
                return;
            case SynExpr.DotLambda dotLambda:
                // _.Name(argument): the call has no receiver to repeat, so only its arguments are mutated.
                InPlainCode(() => DotLambdaArguments(dotLambda.expr));
                return;
            case SynExpr.AddressOf:
                return; // &x needs a variable
            case SynExpr.TypeApp typeApp:
                _skipped.Add(typeApp.expr); // f<int>: the name cannot stand apart from its type arguments
                break;
            case SynExpr.Const constant:
                Constant(constant, once);
                return;
            case SynExpr.Ident ident:
                Name(ident, ident.ident.idRange, once);
                return;
            case SynExpr.LongIdent longIdent:
                LongName(longIdent, once);
                return;
            case SynExpr.App app:
                App(app, once);
                break;
            case SynExpr.New created:
                Construction(created, created.targetType.Range, created.expr, once);
                NamedArguments(created.expr);
                break;
            case SynExpr.TypeTest test:
                Add(test.Range, "pattern.negate", $"not ({Text(test.Range)})", null, once);
                break;
            case SynExpr.Record { copyInfo: { } copy } record:
                string source = Text(copy.Value.Item1.Range);
                Add(record.Range, "with.remove", $"({source})", source, once);
                break;
        }

        if (unit)
        {
            Statement(expression, once);
        }

        InPlainCode(() => Walk(expression, once));
    }

    /// <summary>Walks code whose statements do not belong to the computation expression around it.</summary>
    private void InPlainCode(Action walk) => InComputation(null, walk);

    private void InComputation(string? kind, Action walk)
    {
        string? outer = _computation;
        _computation = kind;
        walk();
        _computation = outer;
    }

    private void DotLambdaArguments(SynExpr expression)
    {
        while (true)
        {
            switch (expression)
            {
                case SynExpr.App app:
                    Expression(app.argExpr, once: false);
                    expression = app.funcExpr;
                    continue;
                case SynExpr.DotGet get:
                    expression = get.expr;
                    continue;
                default:
                    return;
            }
        }
    }

    /// <summary>Visits the children of any syntax node, finding the expressions inside.</summary>
    private void Walk(object node, bool once)
    {
        foreach (PropertyInfo property in Children(node.GetType()))
        {
            object? value = property.GetValue(node);
            if (value is not null)
            {
                Visit(value, once);
            }
        }
    }

    private void Visit(object value, bool once)
    {
        switch (value)
        {
            case SynExpr expression:
                Expression(expression, once);
                break;
            case SynBinding binding:
                Binding(binding, once: false);
                break;
            case SynMemberDefn.LetBindings lets:
                // static let runs once per type, a class's let once per instance.
                foreach (SynBinding binding in lets.bindings)
                {
                    Binding(binding, once: lets.isStatic && binding.valData.SynValInfo.CurriedArgInfos.IsEmpty);
                }

                break;
            case SynMemberDefn.AutoProperty property:
                Expression(property.synExpr, once: property.isStatic);
                break;
            case SynPat or SynType or SynAttributeList or SynAttribute or SynConst or SynValData or SynSimplePats or Ident or SynLongIdent or string:
                break;
            case IEnumerable sequence when IsContainer(value.GetType()):
                foreach (object? item in sequence)
                {
                    if (item is not null)
                    {
                        Visit(item, once);
                    }
                }

                break;
            default:
                Type type = value.GetType();
                if (IsTuple(type))
                {
                    foreach (PropertyInfo item in type.GetProperties().Where(p => p.Name.StartsWith("Item", StringComparison.Ordinal)))
                    {
                        if (item.GetValue(value) is { } part)
                        {
                            Visit(part, once);
                        }
                    }
                }
                else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(FSharpOption<>))
                {
                    if (type.GetProperty("Value")!.GetValue(value) is { } inner)
                    {
                        Visit(inner, once);
                    }
                }
                else if (type.Namespace == "FSharp.Compiler.Syntax")
                {
                    Walk(value, once);
                }

                break;
        }
    }

    private static bool IsContainer(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(FSharpList<>);

    private static bool IsTuple(Type type) =>
        type.IsGenericType && type.FullName?.StartsWith("System.Tuple`", StringComparison.Ordinal) == true;

    /// <summary>The fields of a union case or record that may hold syntax.</summary>
    private static PropertyInfo[] Children(Type type)
    {
        lock (s_children)
        {
            if (!s_children.TryGetValue(type, out PropertyInfo[]? properties))
            {
                // F# marks the fields of unions and records; everything else is computed from them.
                properties = [.. type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.GetCustomAttribute<CompilationMappingAttribute>() is { SourceConstructFlags: SourceConstructFlags.Field })
                    .Where(p => !p.PropertyType.IsValueType || p.PropertyType.IsGenericType)
                    .Where(p => p.PropertyType.Namespace is not "FSharp.Compiler.SyntaxTrivia" and not "FSharp.Compiler.Text" and not "FSharp.Compiler.Xml")];
                s_children[type] = properties;
            }

            return properties;
        }
    }

    /// <summary>
    /// Records a mutant. <paramref name="replacement"/> is the code as a reader would write it; null when that is
    /// <paramref name="code"/> itself.
    /// </summary>
    private void Add(Range range, string mutatorId, string code, string? replacement, bool once, FSharpPlacement placement = FSharpPlacement.Expression, string? description = null)
    {
        if (!_enabled(mutatorId) || (_inHole && code.Contains('"', StringComparison.Ordinal)))
        {
            return;
        }

        (int start, int end) = Span(range);
        if (start < 0 || end > _text.Length || end <= start || !IsBlock(range))
        {
            return;
        }

        _found.Add(new FSharpCandidate(start, end, mutatorId, description ?? FSharpMutators.Describe(mutatorId), code, replacement ?? code, once) { Placement = placement });
    }

    private static bool IsOneLine(Range range) => range.StartLine == range.EndLine;

    /// <summary>
    /// True when the expression can be moved as a block: it sits on one line, or none of its lines starts left of its
    /// first column (a lambda body that hangs back under the line it opened on does).
    /// </summary>
    private bool IsBlock(Range range)
    {
        if (IsOneLine(range))
        {
            return true;
        }

        if (_inHole)
        {
            return false;
        }

        for (int line = range.StartLine + 1; line <= range.EndLine; line++)
        {
            int start = _lineStarts[line - 1];
            int at = start;
            while (at < _text.Length && _text[at] == ' ')
            {
                at++;
            }

            if (at < _text.Length && _text[at] is not ('\r' or '\n') && at - start < range.StartColumn)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>True when placing the mutant would indent the text of a string literal that spans lines.</summary>
    private bool MovesString(FSharpCandidate candidate)
    {
        if (_multiLineStrings.Count == 0 || candidate.Placement == FSharpPlacement.Guard)
        {
            return false;
        }

        int first = Line(candidate.Start), last = Line(candidate.End);
        return first != last && _multiLineStrings.Any(s => s.First <= last && s.Last > first);
    }

    private int Line(int offset)
    {
        int line = Array.BinarySearch(_lineStarts, offset);
        return line >= 0 ? line + 1 : ~line;
    }

    private (int Start, int End) Span(Range range) =>
        (Offset(range.StartLine, range.StartColumn), Offset(range.EndLine, range.EndColumn));

    private int Offset(int line, int column) =>
        line >= 1 && line <= _lineStarts.Length ? _lineStarts[line - 1] + column : -1;

    private string Text(Range range)
    {
        (int start, int end) = Span(range);
        return Text(start, end);
    }

    private string Text(int start, int end) => start >= 0 && end <= _text.Length && end >= start ? _text[start..end] : string.Empty;

    /// <summary>The text of <paramref name="whole"/> with the part at <paramref name="part"/> replaced.</summary>
    private string Edited(Range whole, Range part, string to)
    {
        (int start, int end) = Span(whole);
        (int partStart, int partEnd) = Span(part);
        return string.Concat(Text(start, partStart), to, Text(partEnd, end));
    }

    /// <summary>The compiled name of an operator expression (<c>op_Addition</c>), or null.</summary>
    private static string? OperatorName(SynExpr expression) => LastName(expression) is { } name && name.StartsWith("op_", StringComparison.Ordinal) ? name : null;

    private static string? LastName(SynExpr expression) => LastIdent(expression)?.idText;

    private static Ident? LastIdent(SynExpr expression) => expression switch
    {
        SynExpr.Ident ident => ident.ident,
        SynExpr.LongIdent longIdent => LastIdent(longIdent.longDotId.LongIdent),
        SynExpr.DotGet get => LastIdent(get.longDotId.LongIdent),
        _ => null,
    };

    private static SynExpr Unparenthesize(SynExpr expression)
    {
        while (expression is SynExpr.Paren paren)
        {
            expression = paren.expr;
        }

        return expression;
    }
}

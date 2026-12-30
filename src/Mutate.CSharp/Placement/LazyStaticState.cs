using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace MutateNet.CSharp.Placement;

/// <summary>
/// Finds the mutants that keep code from filling static state the first time it is needed, such as
/// <c>s_table ??= Load();</c> removed, or the condition of <c>if (!s_cache.TryGetValue(key, out var value))</c> changed.
/// </summary>
/// <remarks>
/// A process that filled the field, or added that entry, before shows no difference, so in a warm test host such a mutant survives
/// or not depending on what ran there earlier. The coverage pass does not see it either: the statement runs as often in every run,
/// and only the code it calls runs less.
/// <para>
/// The code of an attribute is the same case: the libraries that read attributes keep what they said for the life of the process.
/// ASP.NET does so with the <c>@rendermode</c> of a component, which Razor writes as an attribute.
/// </para>
/// <para>
/// So is the condition of a <c>Debug.Assert</c> or <c>Trace.Assert</c>. Whether it fails a test is up to <c>Trace.Listeners</c>, which
/// belongs to the whole process: once a test has cleared the list, no assertion fails any more, for any mutant after it.
/// </para>
/// </remarks>
internal sealed class LazyStaticState
{
    /// <summary>The methods that put something into the collection they are called on.</summary>
    private static readonly HashSet<string> s_adding = new(StringComparer.Ordinal)
    {
        "Add", "TryAdd", "AddRange", "AddOrUpdate", "AddFirst", "AddLast", "Insert", "Push", "Enqueue", "Set", "UnionWith",
    };

    /// <summary>The methods that fill what is missing by themselves.</summary>
    private static readonly HashSet<string> s_filling = new(StringComparer.Ordinal)
    {
        "GetOrAdd", "GetOrCreate", "GetOrCreateAsync", "GetOrCreateValue", "EnsureInitialized",
    };

    /// <summary>Code that fills static state once.</summary>
    /// <param name="Whole">All of it, or the check in front of it.</param>
    /// <param name="Deciding">The parts that say whether anything is filled.</param>
    /// <param name="Function">The body of the lambda or local function it is in, which has calls of its own.</param>
    private sealed record Fill(TextSpan Whole, TextSpan[] Deciding, TextSpan? Function);

    private readonly SemanticModel _model;
    private readonly CancellationToken _cancellationToken;
    private readonly List<Fill> _fills = [];
    private readonly List<TextSpan> _attributes = [];
    private readonly List<TextSpan> _assertions = [];

    private LazyStaticState(SemanticModel model, CancellationToken cancellationToken) => (_model, _cancellationToken) = (model, cancellationToken);

    /// <summary>Looks through one file.</summary>
    public static LazyStaticState Find(SemanticModel model, CancellationToken cancellationToken)
    {
        var state = new LazyStaticState(model, cancellationToken);
        foreach (SyntaxNode node in model.SyntaxTree.GetRoot(cancellationToken).DescendantNodes())
        {
            state.Visit(node);
        }

        return state;
    }

    /// <summary>
    /// True when <paramref name="mutated"/> holds such code, or is part of what decides whether the state is filled. The code that
    /// fills it is not meant: it runs once, which the coverage pass does see.
    /// </summary>
    public bool IsKeptFromFilling(SyntaxNode mutated) => _attributes.Any(a => a.Contains(mutated.Span)) || _assertions.Any(a => a.Contains(mutated.Span)) || _fills.Any(fill =>
        (mutated.Span.Contains(fill.Whole) && fill.Function?.Contains(mutated.Span) != false)
        || fill.Deciding.Any(d => d.Contains(mutated.Span)));

    private static bool IsAttribute(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? parent = type.BaseType; parent is not null; parent = parent.BaseType)
        {
            if (parent is { Name: "Attribute", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Debug.Assert(condition) or Trace.Assert(condition), however it is written.</summary>
    private bool IsAssertion(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Assert" } or IdentifierNameSyntax { Identifier.ValueText: "Assert" }
        && _model.GetSymbolInfo(call, _cancellationToken).Symbol is IMethodSymbol
        {
            ContainingType: { Name: "Debug" or "Trace", ContainingNamespace: { Name: "Diagnostics", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } },
        };

    private void Visit(SyntaxNode node)
    {
        switch (node)
        {
            case ClassDeclarationSyntax { BaseList: not null } declaration when _model.GetDeclaredSymbol(declaration, _cancellationToken) is { } type && IsAttribute(type):
                _attributes.Add(declaration.Span);
                break;

            case AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression):
                if (Filled(assignment) is not null)
                {
                    Add(assignment);
                }

                break;
            case IfStatementSyntax @if:
                Decision(@if, @if.Condition, AfterCheck(@if));
                break;
            case BinaryExpressionSyntax coalesce when coalesce.IsKind(SyntaxKind.CoalesceExpression):
                Decision(coalesce, coalesce.Left, [coalesce.Right]);
                break;
            case ConditionalExpressionSyntax conditional:
                Decision(conditional, conditional.Condition, [conditional.WhenTrue, conditional.WhenFalse]);
                break;
            case SwitchExpressionSyntax @switch:
                Decision(@switch, @switch.GoverningExpression, @switch.Arms);
                break;
            case InvocationExpressionSyntax { ArgumentList.Arguments: [var condition, ..] } call when IsAssertion(call):
                _assertions.Add(condition.Span);
                break;
            case InvocationExpressionSyntax call when FillsItself(call):
                // s_cache.GetOrAdd(key, Load): the key decides, the function given runs once.
                Add(call, call.ArgumentList.Arguments.Select(a => a.Expression).Where(a => a is not AnonymousFunctionExpressionSyntax).Select(a => a.Span));
                break;
        }
    }

    /// <summary>if (s_table == null) { s_table = Load(); }, s_table ?? (s_table = Load()), and the same with a flag or an entry of a collection.</summary>
    private void Decision(SyntaxNode whole, ExpressionSyntax condition, IEnumerable<SyntaxNode> rest)
    {
        // if (s_seen.Add(item)) both asks and fills.
        SyntaxNode[] asking = [.. condition.DescendantNodesAndSelf().Where(IsFilling)];
        SyntaxNode[] filling = [.. rest.SelectMany(r => r.DescendantNodesAndSelf()).Where(IsFilling)];
        if (asking.Any(n => Filled(n) is not null))
        {
            Add(whole, [condition.Span]);
        }
        else
        {
            AddWhenRead(whole, condition, filling);
        }
    }

    /// <summary>Adds the decision when its condition reads state that <paramref name="filling"/> fills.</summary>
    private void AddWhenRead(SyntaxNode whole, ExpressionSyntax condition, SyntaxNode[] filling)
    {
        var deciding = new List<TextSpan> { condition.Span };
        var read = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (IdentifierNameSyntax name in condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            ISymbol? symbol = _model.GetSymbolInfo(name, _cancellationToken).Symbol;
            if (IsShared(symbol, name))
            {
                read.Add(symbol!);
            }
            else if (symbol is ILocalSymbol local && ValueOf(local) is { } value && !value.Span.Contains(name.Span))
            {
                // var value = s_cache.GetValueOrDefault(key); if (value == null) ...
                ISymbol[] behind = [.. value.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Select(n => Shared(n)).OfType<ISymbol>()];
                read.UnionWith(behind);
                if (behind.Length > 0)
                {
                    deciding.Add(value.Span);
                }
            }
        }

        if (filling.Any(n => Filled(n) is { } filled && read.Contains(filled)))
        {
            Add(whole, deciding);
        }
    }

    private void Add(SyntaxNode whole, params IEnumerable<TextSpan> deciding)
    {
        SyntaxNode? function = whole.Ancestors().FirstOrDefault(a => a is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax);
        TextSpan? body = function switch
        {
            AnonymousFunctionExpressionSyntax anonymous => anonymous.Body.Span,
            LocalFunctionStatementSyntax local => local.Span,
            _ => null,
        };
        _fills.Add(new Fill(whole.Span, [.. deciding], body));
    }

    /// <summary>What runs or not depending on the condition: the branches, and all that follows when a branch leaves (<c>if (found) return value;</c>).</summary>
    private static IEnumerable<SyntaxNode> AfterCheck(IfStatementSyntax @if)
    {
        IEnumerable<SyntaxNode> branches = @if.Else is null ? [@if.Statement] : [@if.Statement, @if.Else];
        return (Leaves(@if.Statement) || Leaves(@if.Else?.Statement)) && @if.Parent is BlockSyntax block
            ? branches.Concat(block.Statements.SkipWhile(s => s != @if).Skip(1))
            : branches;
    }

    private static bool Leaves(StatementSyntax? statement) => statement switch
    {
        BlockSyntax block => Leaves(block.Statements.LastOrDefault()),
        ReturnStatementSyntax or ThrowStatementSyntax or ContinueStatementSyntax or BreakStatementSyntax => true,
        YieldStatementSyntax yield => yield.IsKind(SyntaxKind.YieldBreakStatement),
        _ => false,
    };

    /// <summary>True for code that may fill something, by its shape alone.</summary>
    private static bool IsFilling(SyntaxNode node) => node switch
    {
        AssignmentExpressionSyntax => true,
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } when s_adding.Contains(member.Name.Identifier.ValueText) || s_filling.Contains(member.Name.Identifier.ValueText) => true,
        ArgumentSyntax argument => argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword),
        _ => false,
    };

    /// <summary>The shared state that code fills: a field it assigns or passes by reference, or a collection it puts something in.</summary>
    private ISymbol? Filled(SyntaxNode node) => node switch
    {
        AssignmentExpressionSyntax { Left: ElementAccessExpressionSyntax entry } => Collection(entry.Expression),
        AssignmentExpressionSyntax assignment => Shared(assignment.Left),
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } => Collection(member.Expression),
        _ => Shared(((ArgumentSyntax)node).Expression),
    };

    private bool FillsItself(InvocationExpressionSyntax call)
    {
        if (call.Expression is not MemberAccessExpressionSyntax member)
        {
            return false;
        }

        string name = member.Name.Identifier.ValueText;
        if (!s_filling.Contains(name)
            && !(name == "GetValue" && call.ArgumentList.Arguments.Count == 2 && _model.GetSymbolInfo(call, _cancellationToken).Symbol?.ContainingType.Name == "ConditionalWeakTable"))
        {
            return false;
        }

        // LazyInitializer.EnsureInitialized(ref s_table, Load)
        return Collection(member.Expression) is not null
            || call.ArgumentList.Arguments.Any(a => a.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) && Shared(a.Expression) is not null);
    }

    /// <summary>The shared state a collection belongs to: <c>s_cache</c>, or <c>s_state</c> in <c>s_state.Items</c>.</summary>
    private ISymbol? Collection(ExpressionSyntax? expression)
    {
        while (expression is not null)
        {
            if (Shared(expression) is { } shared)
            {
                return shared;
            }

            expression = expression switch
            {
                MemberAccessExpressionSyntax member => member.Expression,
                ElementAccessExpressionSyntax entry => entry.Expression,
                ParenthesizedExpressionSyntax parenthesized => parenthesized.Expression,
                PostfixUnaryExpressionSyntax postfix => postfix.Operand, // s_cache!
                CastExpressionSyntax cast => cast.Expression,
                _ => null,
            };
        }

        return null;
    }

    private ISymbol? Shared(ExpressionSyntax expression) =>
        expression is IdentifierNameSyntax or MemberAccessExpressionSyntax && _model.GetSymbolInfo(expression, _cancellationToken).Symbol is { } symbol && IsShared(symbol, expression)
            ? symbol
            : null;

    /// <summary>
    /// True for state that all code in the process shares: a static field or property, or a variable that lives on in a function
    /// that is returned (<c>var cache = new Dictionary&lt;K, V&gt;(); return key =&gt; ...</c>), which is often kept in a static field.
    /// </summary>
    private static bool IsShared(ISymbol? symbol, SyntaxNode use) => symbol switch
    {
        IFieldSymbol field => field is { IsStatic: true, IsConst: false },
        IPropertySymbol property => property.IsStatic,
        ILocalSymbol local => local.DeclaringSyntaxReferences is [var reference]
            && use.SyntaxTree == reference.SyntaxTree
            && use.Ancestors().OfType<AnonymousFunctionExpressionSyntax>().Any(f => f.Parent is ReturnStatementSyntax { Parent: BlockSyntax block } && block.Statements.Any(s => s is LocalDeclarationStatementSyntax && s.Span.Contains(reference.Span))),
        _ => false,
    };

    /// <summary>Where a variable gets its first value: its initializer, or the call or pattern that declares it.</summary>
    private ExpressionSyntax? ValueOf(ILocalSymbol local) => local.DeclaringSyntaxReferences is [var reference]
        ? reference.GetSyntax(_cancellationToken) switch
        {
            VariableDeclaratorSyntax declarator => declarator.Initializer?.Value,
            SingleVariableDesignationSyntax designation => designation.Ancestors().TakeWhile(a => a is not StatementSyntax).OfType<ExpressionSyntax>().FirstOrDefault(e => e is InvocationExpressionSyntax or IsPatternExpressionSyntax),
            _ => null,
        }
        : null;
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// Empties the body of a method, constructor, accessor or local function. A body that returns a value returns
/// <c>default</c> instead, and an iterator yields nothing.
/// </summary>
internal sealed class BlockMutator : IMutator
{
    private static readonly MutatorDescriptor s_remove = new("block.remove", "block", "{ body } → { } (or return default)");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_remove];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.Block];

    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var body = (BlockSyntax)node;
        if (body.Statements.Count == 0 || body.Parent is null)
        {
            return;
        }

        if (body.Parent is IfStatementSyntax or ElseClauseSyntax or WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax
            or ForEachStatementSyntax or ForEachVariableStatementSyntax or UsingStatementSyntax or LockStatementSyntax
            or TryStatementSyntax or CatchClauseSyntax or FinallyClauseSyntax)
        {
            MutateInnerBlock(body, model, output);
            return;
        }

        IMethodSymbol? method = body.Parent switch
        {
            BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax =>
                model.GetDeclaredSymbol(body.Parent, cancellationToken) as IMethodSymbol,
            _ => null,
        };

        if (method is null
            || method.MethodKind is MethodKind.StaticConstructor or MethodKind.Destructor
            || method.ReturnsByRef || method.ReturnsByRefReadonly
            || method.Parameters.Any(p => p.RefKind == RefKind.Out))
        {
            // Static constructors run once per process; out parameters must be assigned; ref returns need a variable.
            return;
        }

        BlockSyntax? replacement = Replacement(method, body);
        if (replacement is not null)
        {
            output.Add(new(body, replacement, s_remove.Id, s_remove.Description));
        }
    }

    /// <summary>
    /// Empties the body of an if, else, loop, using, lock, try, catch or finally. A body of one statement is left to
    /// the statement mutators, unless it returns a value. When the body cannot finish (it returns or throws), emptying it must not open a
    /// path the compiler rejects.
    /// </summary>
    private static void MutateInnerBlock(BlockSyntax body, SemanticModel model, List<MutationCandidate> output)
    {
        // "return value;" gets no statement mutant of its own, so its block is the only way to skip it.
        if (body.Statements.Count == 1 && body.Statements[0] is ExpressionStatementSyntax or ReturnStatementSyntax { Expression: null }
            or ThrowStatementSyntax or BreakStatementSyntax or ContinueStatementSyntax or YieldStatementSyntax)
        {
            return;
        }

        if (model.AnalyzeControlFlow(body)?.EndPointIsReachable != true && !StatementMutator.KeepsFlowValid(body, model, default))
        {
            return;
        }

        output.Add(new(body, Block(), s_remove.Id, s_remove.Description));
    }

    private static BlockSyntax? Replacement(IMethodSymbol method, BlockSyntax body)
    {
        if (method.IsIterator || ContainsYield(body))
        {
            return Block(YieldStatement(SyntaxKind.YieldBreakStatement));
        }

        if (method.ReturnsVoid)
        {
            return Block();
        }

        if (method.IsAsync && method.ReturnType is INamedTypeSymbol { IsGenericType: false })
        {
            return Block(); // async Task or ValueTask: nothing to return
        }

        ITypeSymbol returned = method.IsAsync && method.ReturnType is INamedTypeSymbol { TypeArguments: [var result] } ? result : method.ReturnType;

        // "default!" needs C# 8; older projects (.NET Framework) get "default(T)".
        return Block(ReturnStatement(body.SyntaxTree.Options is CSharpParseOptions { LanguageVersion: < LanguageVersion.CSharp8 }
            ? DefaultExpression(ParseTypeName(returned.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)))
            : PostfixUnaryExpression(SyntaxKind.SuppressNullableWarningExpression, LiteralExpression(SyntaxKind.DefaultLiteralExpression))));
    }

    private static bool ContainsYield(BlockSyntax body) =>
        body.DescendantNodes(n => n is not AnonymousFunctionExpressionSyntax and not LocalFunctionStatementSyntax)
            .OfType<YieldStatementSyntax>()
            .Any();
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Property;

/// <summary>
/// For performance tests (<c>Check.Faster</c>): a method with a loop takes ten times as long and does the same work.
/// Only a test that measures time can tell.
/// It is placed around the method (<see cref="Placement.MutationShape.Slow"/>), so that both sides of a comparison carry
/// the cost of the other mutants' switches; the replacement is what the report shows.
/// </summary>
internal sealed class PerformanceMutator : IMutator
{
    internal const string SlowId = "property.performance.slow-down";

    private static readonly MutatorDescriptor s_slow = PropertyMutator.Descriptor("performance.slow-down", "a method with a loop takes ten times as long");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_slow];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.Block];

    // The replacement calls the runtime, which the original compilation does not hold.
    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var body = (BlockSyntax)node;
        if (body.Parent is not (BaseMethodDeclarationSyntax or AccessorDeclarationSyntax)
            || model.GetDeclaredSymbol(body.Parent, cancellationToken) is not IMethodSymbol { IsAsync: false } method
            || method.MethodKind is MethodKind.StaticConstructor or MethodKind.Destructor)
        {
            return;
        }

        SyntaxNode[] own = [.. body.DescendantNodes(n => n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))];
        if (own.Any(n => n is ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax)
            && !own.Any(n => n is YieldStatementSyntax))
        {
            StatementSyntax slowed = UsingStatement(null, InvocationExpression(ParseExpression("global::MutateNet.Runtime.PropertyMutants.Slow")), body);
            output.Add(new(body, Block(slowed), s_slow.Id, s_slow.Description));
        }
    }
}

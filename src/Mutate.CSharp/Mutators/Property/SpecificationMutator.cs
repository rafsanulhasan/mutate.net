using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Property;

/// <summary>
/// For specification tests (CsCheck's <c>Spec</c>, FsCheck's state machines): sends the code to the wrong state, by
/// replacing a value of one of the project's enums where it is assigned, returned or passed on.
/// </summary>
internal sealed class SpecificationMutator : IMutator
{
    private static readonly MutatorDescriptor s_state = PropertyMutator.Descriptor("specification.wrong-state", "State.A → State.B where a state is assigned, returned or passed on");

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_state];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.SimpleMemberAccessExpression];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        var access = (MemberAccessExpressionSyntax)node;
        if (!IsPassedOn(access)
            || model.GetSymbolInfo(access, cancellationToken).Symbol is not IFieldSymbol { HasConstantValue: true, ContainingType: { TypeKind: TypeKind.Enum } type } current
            || !type.Locations.Any(l => l.IsInSource)
            || type.GetAttributes().Any(a => a.AttributeClass?.Name == "FlagsAttribute"))
        {
            return;
        }

        IFieldSymbol[] members = [.. type.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue)];
        int index = Array.FindIndex(members, m => m.Name == current.Name);
        IFieldSymbol? next = members.Skip(index + 1).Concat(members.Take(index)).FirstOrDefault(m => !Equals(m.ConstantValue, current.ConstantValue));
        if (next is not null)
        {
            output.Add(new(access, access.WithName(IdentifierName(Identifier(next.Name))).WithoutTrivia(), s_state.Id, s_state.Description));
        }
    }

    /// <summary>Where the value goes somewhere, rather than being compared (the equality mutators cover that).</summary>
    private static bool IsPassedOn(ExpressionSyntax expression)
    {
        SyntaxNode node = expression;
        while (true)
        {
            switch (node.Parent)
            {
                case ParenthesizedExpressionSyntax:
                case ConditionalExpressionSyntax conditional when conditional.Condition != node:
                case SwitchExpressionArmSyntax arm when arm.Expression == node:
                case SwitchExpressionSyntax switchExpression when switchExpression.GoverningExpression != node:
                    node = node.Parent;
                    continue;
                case AssignmentExpressionSyntax assignment:
                    return assignment.Right == node;
                case ReturnStatementSyntax or ArrowExpressionClauseSyntax or ArgumentSyntax or EqualsValueClauseSyntax:
                    return true;
                default:
                    return false;
            }
        }
    }
}

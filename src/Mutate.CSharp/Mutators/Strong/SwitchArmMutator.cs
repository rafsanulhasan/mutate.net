using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;

namespace MutateNet.CSharp.Mutators.Strong;

/// <summary>
/// Deletes one arm of a switch expression (not the discard arm) or one section of a switch statement (not the
/// default section), so the value falls through to the arms that follow (strong profile).
/// </summary>
internal sealed class SwitchArmMutator : IMutator
{
    private static readonly MutatorDescriptor s_arm = new("switch.remove-arm", "switch", "remove a switch expression arm (not the discard arm)") { Profile = MutatorProfile.Strong };
    private static readonly MutatorDescriptor s_section = new("switch.remove-section", "switch", "remove a switch statement section (not the default section)") { Profile = MutatorProfile.Strong };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_arm, s_section];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.SwitchExpression, SyntaxKind.SwitchStatement];

    public bool RequiresTypeCheck => true;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        switch (node)
        {
            case SwitchExpressionSyntax expression:
                for (int i = 0; i < expression.Arms.Count; i++)
                {
                    if (expression.Arms[i].Pattern is not DiscardPatternSyntax)
                    {
                        // The type check leaves an only arm alone: without it the switch has no type.
                        SwitchExpressionSyntax replacement = expression.WithArms(expression.Arms.RemoveAt(i)).WithoutTrivia();
                        output.Add(new(expression, replacement, s_arm.Id, s_arm.Description));
                    }
                }

                break;

            case SwitchStatementSyntax { Sections.Count: > 1 } statement when CanRemoveSections(statement):
                for (int i = 0; i < statement.Sections.Count; i++)
                {
                    if (statement.Sections[i].Labels.Any(l => l is DefaultSwitchLabelSyntax))
                    {
                        continue;
                    }

                    SwitchStatementSyntax replacement = statement.WithSections(statement.Sections.RemoveAt(i)).WithoutTrivia();
                    output.Add(new(statement, replacement, s_section.Id, s_section.Description));
                }

                break;
        }
    }

    /// <summary>
    /// The sections of a switch share one scope: a local declared in one section can be used in another, and goto case
    /// jumps between them. Labels would also be declared twice once the statement is duplicated.
    /// </summary>
    private static bool CanRemoveSections(SwitchStatementSyntax statement)
    {
        foreach (SwitchSectionSyntax section in statement.Sections)
        {
            if (section.Statements.Any(s => s is LocalDeclarationStatementSyntax or LocalFunctionStatementSyntax))
            {
                return false;
            }
        }

        return !statement.DescendantNodes().Any(n => n is LabeledStatementSyntax
            || n.IsKind(SyntaxKind.GotoCaseStatement) || n.IsKind(SyntaxKind.GotoDefaultStatement));
    }
}

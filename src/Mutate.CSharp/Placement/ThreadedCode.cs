using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;

namespace MutateNet.CSharp.Placement;

/// <summary>
/// Finds the members of a file that work with locks, atomic operations, shared collections or threads (<see cref="Mutant.UsesThreads"/>).
/// It reads names and not types: a wrong guess costs one more run of a survivor's tests, and never a verdict.
/// </summary>
internal sealed class ThreadedCode
{
    // The fields and properties of the file that hold such a thing. Its parts in other files are not seen.
    private readonly HashSet<string> _shared = new(StringComparer.Ordinal);
    private readonly Dictionary<SyntaxNode, bool> _members = [];
    private readonly bool _any;

    public ThreadedCode(SyntaxNode root)
    {
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            _any |= Uses(node);
            switch (node)
            {
                case FieldDeclarationSyntax field when field.Modifiers.Any(SyntaxKind.VolatileKeyword) || Names(field.Declaration.Type):
                    _any = true;
                    _shared.UnionWith(field.Declaration.Variables.Select(v => v.Identifier.ValueText));
                    break;
                case PropertyDeclarationSyntax property when Names(property.Type):
                    _shared.Add(property.Identifier.ValueText);
                    break;
                case ParameterSyntax { Type: { } type, Parent.Parent: TypeDeclarationSyntax } parameter when Names(type):
                    _shared.Add(parameter.Identifier.ValueText);
                    break;
            }
        }
    }

    /// <summary>Whether <paramref name="node"/> is in such a member.</summary>
    public bool Contains(SyntaxNode node)
    {
        if (!_any)
        {
            return false;
        }

        SyntaxNode member = node.FirstAncestorOrSelf<MemberDeclarationSyntax>(m => m is not BaseTypeDeclarationSyntax and not BaseNamespaceDeclarationSyntax) ?? node;
        if (!_members.TryGetValue(member, out bool uses))
        {
            _members[member] = uses = member.DescendantNodesAndSelf().Any(Uses);
        }

        return uses;
    }

    private bool Uses(SyntaxNode node) =>
        node is LockStatementSyntax || (node is SimpleNameSyntax { Identifier.ValueText: var name } && (ThreadingNames.Contains(name) || _shared.Contains(name)));

    private static bool Names(TypeSyntax type) => type.DescendantNodesAndSelf().OfType<SimpleNameSyntax>().Any(n => ThreadingNames.Contains(n.Identifier.ValueText));
}

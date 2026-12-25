using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;

namespace MutateNet.CSharp;

/// <summary>
/// Computes stable keys: hash of (file, enclosing type and member, the member's tokens without trivia,
/// mutator id, token position of the mutated node inside the member). Reformatting the member, or editing
/// any other member, leaves the key unchanged.
/// </summary>
internal static class MutantKeys
{
    public static MutantKey[] Compute(string relativePath, List<GeneratedMutation> mutations)
    {
        var keys = new MutantKey[mutations.Count];
        var members = new Dictionary<SyntaxNode, MemberInfo>();
        var seen = new Dictionary<MutantKey, int>();
        for (int i = 0; i < mutations.Count; i++)
        {
            SyntaxNode mutated = mutations[i].Mutated;
            SyntaxNode member = EnclosingMember(mutated);
            if (!members.TryGetValue(member, out MemberInfo info))
            {
                members[member] = info = MemberInfo.Create(member);
            }

            int firstToken = info.TokenIndexAt(mutated.SpanStart);
            int tokenCount = info.TokenIndexAt(mutated.Span.End) - firstToken;
            MutantKey key = MutantKeyBuilder.Create()
                .Append(relativePath)
                .Append(info.Path)
                .Append(info.ContentHash.ToString())
                .Append(MutatorVersions.KeyOf(mutations[i].MutatorId))
                .Append(firstToken)
                .Append(tokenCount)
                .Build();

            // One piece of static markup is one token, however many mutants change a part of it.
            int same = seen.GetValueOrDefault(key);
            seen[key] = same + 1;
            keys[i] = same == 0 ? key : MutantKeyBuilder.Create().Append(key.ToString()).Append(same).Build();
        }

        return keys;
    }

    private static SyntaxNode EnclosingMember(SyntaxNode node)
    {
        foreach (SyntaxNode ancestor in node.AncestorsAndSelf())
        {
            if (ancestor is MemberDeclarationSyntax and not BaseTypeDeclarationSyntax and not BaseNamespaceDeclarationSyntax)
            {
                return ancestor;
            }
        }

        return node.SyntaxTree.GetRoot();
    }

    private readonly record struct MemberInfo(string Path, MutantKey ContentHash, int[] TokenStarts)
    {
        public static MemberInfo Create(SyntaxNode member)
        {
            var path = new System.Text.StringBuilder();
            foreach (SyntaxNode ancestor in member.Ancestors().Reverse())
            {
                switch (ancestor)
                {
                    case BaseNamespaceDeclarationSyntax ns:
                        path.Append(ns.Name).Append('.');
                        break;
                    case BaseTypeDeclarationSyntax type:
                        path.Append(type.Identifier.ValueText).Append('.');
                        break;
                }
            }

            var builder = MutantKeyBuilder.Create();
            var starts = new List<int>();
            foreach (SyntaxToken token in member.DescendantTokens())
            {
                builder.Append(token.Text);
                starts.Add(token.SpanStart);
            }

            return new MemberInfo(path.ToString(), builder.Build(), [.. starts]);
        }

        /// <summary>The index of the first token that starts at or after <paramref name="position"/>.</summary>
        public int TokenIndexAt(int position)
        {
            int index = Array.BinarySearch(TokenStarts, position);
            return index >= 0 ? index : ~index;
        }
    }
}

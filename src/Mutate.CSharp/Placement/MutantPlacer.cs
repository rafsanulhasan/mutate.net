using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Placement;

/// <summary>A mutation ready to place: the site to wrap, what to put there when the mutant is active, and its id.</summary>
internal readonly record struct PlacedMutation(int Id, SyntaxNode Replacement);

/// <summary>
/// Rewrites a tree into mutant schemata: every site becomes a switch on the active mutant id, so one
/// compiled assembly holds every mutant. Expressions become nested conditionals and statements become
/// if/else chains. Sites nest: a site's original branch keeps the (placed) mutants of its children.
/// </summary>
internal sealed class MutantPlacer : CSharpSyntaxRewriter
{
    /// <summary>Annotation on the node that wraps a site; its data lists the mutant ids placed there.</summary>
    public const string SiteAnnotationKind = "MutateNet.Site";

    /// <summary>Annotation on the branch that runs when one mutant is active; its data is the mutant id.</summary>
    public const string BranchAnnotationKind = "MutateNet.Branch";

    private static readonly ExpressionSyntax s_isMethod = ParseExpression("global::MutateNet.Runtime.MutantControl.Is");
    private static readonly ExpressionSyntax s_discardMethod = ParseExpression("global::MutateNet.Runtime.MutantControl.Discard");

    private readonly IReadOnlyDictionary<SyntaxNode, List<PlacedMutation>> _sites;

    private MutantPlacer(IReadOnlyDictionary<SyntaxNode, List<PlacedMutation>> sites) => _sites = sites;

    /// <summary>Places every mutation in <paramref name="sites"/> (keyed by original-tree nodes) into <paramref name="root"/>.</summary>
    public static SyntaxNode Place(SyntaxNode root, IReadOnlyDictionary<SyntaxNode, List<PlacedMutation>> sites) =>
        sites.Count == 0 ? root : new MutantPlacer(sites).Visit(root)!;

    public override SyntaxNode? Visit(SyntaxNode? node)
    {
        if (node is null)
        {
            return null;
        }

        SyntaxNode? visited = base.Visit(node);
        if (visited is null || !_sites.TryGetValue(node, out List<PlacedMutation>? mutations) || mutations.Count == 0)
        {
            return visited;
        }

        return visited switch
        {
            StatementSyntax statement => PlaceStatement(statement, mutations, node.Parent),
            ExpressionSyntax expression when node.Parent is ForStatementSyntax loop && loop.Incrementors.Contains((ExpressionSyntax)node) =>
                // A for incrementor must be a statement expression: a call that takes the switch is one.
                InvocationExpression(s_discardMethod, ArgumentList(SingletonSeparatedList(Argument(PlaceExpression(expression, mutations)))))
                    .WithTriviaFrom(expression),
            ExpressionSyntax expression => PlaceExpression(expression, mutations),
            _ => visited,
        } as SyntaxNode;
    }

    private static InvocationExpressionSyntax IsActive(int id) =>
        InvocationExpression(
            s_isMethod,
            ArgumentList(SingletonSeparatedList(Argument(LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(id))))));

    private static ParenthesizedExpressionSyntax PlaceExpression(ExpressionSyntax original, List<PlacedMutation> mutations)
    {
        ExpressionSyntax result = ParenthesizedExpression(original.WithoutTrivia());
        for (int i = mutations.Count - 1; i >= 0; i--)
        {
            PlacedMutation mutation = mutations[i];
            ExpressionSyntax branch = ParenthesizedExpression(((ExpressionSyntax)mutation.Replacement).WithoutTrivia())
                .WithAdditionalAnnotations(new SyntaxAnnotation(BranchAnnotationKind, Id(mutation.Id)));
            result = ConditionalExpression(IsActive(mutation.Id), branch, result);
        }

        return ParenthesizedExpression(result)
            .WithAdditionalAnnotations(new SyntaxAnnotation(SiteAnnotationKind, Ids(mutations)))
            .WithTriviaFrom(original);
    }

    private static StatementSyntax PlaceStatement(StatementSyntax original, List<PlacedMutation> mutations, SyntaxNode? parent)
    {
        StatementSyntax result = original is BlockSyntax ? original.WithoutTrivia() : Block(original.WithoutTrivia());
        for (int i = mutations.Count - 1; i >= 0; i--)
        {
            PlacedMutation mutation = mutations[i];
            var replacement = (StatementSyntax)mutation.Replacement;
            BlockSyntax branch = (replacement is BlockSyntax block ? block : Block(replacement.WithoutTrivia()))
                .WithAdditionalAnnotations(new SyntaxAnnotation(BranchAnnotationKind, Id(mutation.Id)));
            result = IfStatement(IsActive(mutation.Id), branch, ElseClause(result));
        }

        if (original is BlockSyntax && parent is not BlockSyntax)
        {
            // A method, accessor or local function body must stay a block.
            result = Block(result);
        }

        return result
            .WithAdditionalAnnotations(new SyntaxAnnotation(SiteAnnotationKind, Ids(mutations)))
            .WithTriviaFrom(original);
    }

    private static string Id(int id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Ids(List<PlacedMutation> mutations) => string.Join(',', mutations.Select(m => Id(m.Id)));

    /// <summary>Reads the ids stored in a site annotation.</summary>
    public static IEnumerable<int> ParseIds(string? data) =>
        string.IsNullOrEmpty(data)
            ? []
            : data.Split(',').Select(s => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Placement;

/// <summary>A mutation ready to place: the site to wrap, what to put there when the mutant is active, and its id.</summary>
internal readonly record struct PlacedMutation(int Id, SyntaxNode Replacement, MutationShape Shape = MutationShape.Replace, bool CoveredByReads = false);

/// <summary>How a mutant is placed.</summary>
internal enum MutationShape
{
    /// <summary>The site is switched between the original and the replacement.</summary>
    Replace,

    /// <summary>Like <see cref="Replace"/>, for the body of a void lambda or member: the value of the switch is thrown away.</summary>
    Discard,

    /// <summary>
    /// A call that is the body of a void lambda or member, not made while the mutant is active: <c>x.M(a)</c> becomes
    /// <c>(Is(id) ? null : x)?.M(a)</c>, which is still a statement expression and does not evaluate <c>a</c> then.
    /// </summary>
    SkipCall,

    /// <summary>
    /// A block that runs as it is, with its other mutants' switches, and takes longer while the mutant is active. Run
    /// without the switches, as a replacement is, a short loop would be faster than the original, not slower.
    /// </summary>
    Slow,

    /// <summary>A bool expression is or-ed with the switch: true while the mutant is active.</summary>
    True,

    /// <summary>A bool expression is and-ed with the negated switch: false while the mutant is active.</summary>
    False,

    /// <summary>A bool expression is xor-ed with the switch: negated while the mutant is active.</summary>
    Negate,

    /// <summary><c>A &amp;&amp; B</c> becomes <c>A ? (Is(id) || B) : (Is(id) &amp;&amp; B)</c>, so A appears once.</summary>
    AndToOr,

    /// <summary><c>A || B</c> becomes <c>A ? (!Is(id) || B) : (!Is(id) &amp;&amp; B)</c>, so A appears once.</summary>
    OrToAnd,
}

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

    /// <summary>Annotation on a recorded read of a static field; its data is the first and the last mutant id of the field.</summary>
    private const string ReadAnnotationKind = "MutateNet.Read";

    private static readonly ExpressionSyntax s_isMethod = ParseExpression("global::MutateNet.Runtime.MutantControl.Is");
    private static readonly ExpressionSyntax s_discardMethod = ParseExpression("global::MutateNet.Runtime.MutantControl.Discard");

    private static readonly ExpressionSyntax s_slowMethod = ParseExpression("global::MutateNet.Runtime.PropertyMutants.Slow");

    private static readonly ExpressionSyntax s_isUnrecordedMethod = ParseExpression("global::MutateNet.Runtime.MutantControl.IsUnrecorded");
    private static readonly ExpressionSyntax s_readMethod = ParseExpression("global::MutateNet.Runtime.MutantControl.Read");

    private readonly IReadOnlyDictionary<SyntaxNode, List<PlacedMutation>> _sites;
    private readonly IReadOnlyDictionary<SyntaxNode, FieldMutants> _reads;

    private MutantPlacer(IReadOnlyDictionary<SyntaxNode, List<PlacedMutation>> sites, IReadOnlyDictionary<SyntaxNode, FieldMutants> reads)
    {
        _sites = sites;
        _reads = reads;
    }

    /// <summary>
    /// Places every mutation in <paramref name="sites"/> (keyed by original-tree nodes) into <paramref name="root"/>, and records
    /// the reads of static fields in <paramref name="reads"/> as coverage of the fields' mutants.
    /// </summary>
    public static SyntaxNode Place(SyntaxNode root, IReadOnlyDictionary<SyntaxNode, List<PlacedMutation>> sites, IReadOnlyDictionary<SyntaxNode, FieldMutants> reads) =>
        sites.Count + reads.Count == 0 ? root : new MutantPlacer(sites, reads).Visit(root)!;

    public override SyntaxNode? Visit(SyntaxNode? node)
    {
        SyntaxNode? visited = base.Visit(node);
        if (node is not null && visited is ExpressionSyntax field && _reads.TryGetValue(node, out FieldMutants mutants))
        {
            visited = InvocationExpression(s_readMethod, ArgumentList(SeparatedList([Argument(field.WithoutTrivia()), Number(mutants.First), Number(mutants.Last)])))
                .WithAdditionalAnnotations(new SyntaxAnnotation(ReadAnnotationKind, $"{Id(mutants.First)},{Id(mutants.Last)}"))
                .WithTriviaFrom(field);
        }

        if (node is null || !_sites.TryGetValue(node, out List<PlacedMutation>? mutations))
        {
            return visited;
        }

        return visited switch
        {
            StatementSyntax statement => PlaceStatement(statement, mutations, node.Parent),
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax called } call when mutations[0].Shape == MutationShape.SkipCall =>
                ConditionalAccessExpression(PlaceExpression(called.Expression, mutations), call.WithExpression(MemberBindingExpression(called.Name)).WithoutTrivia())
                    .WithTriviaFrom(call),
            ExpressionSyntax expression when mutations[0].Shape == MutationShape.Discard || (node.Parent is ForStatementSyntax loop && loop.Incrementors.Contains((ExpressionSyntax)node)) =>
                // A for incrementor and a void body must be a statement expression: a call that takes the switch is one.
                InvocationExpression(s_discardMethod, ArgumentList(SingletonSeparatedList(Argument(PlaceExpression(expression, mutations)))))
                    .WithTriviaFrom(expression),
            ExpressionSyntax expression when mutations[0].Shape != MutationShape.Replace => PlaceInPlace(expression, mutations),
            ExpressionSyntax expression => PlaceExpression(expression, mutations),
            _ => visited,
        } as SyntaxNode;
    }

    private static InvocationExpressionSyntax IsActive(int id) => InvocationExpression(s_isMethod, ArgumentList(SingletonSeparatedList(Number(id))));

    private static InvocationExpressionSyntax IsActive(PlacedMutation mutation) =>
        mutation.CoveredByReads ? InvocationExpression(s_isUnrecordedMethod, ArgumentList(SingletonSeparatedList(Number(mutation.Id)))) : IsActive(mutation.Id);

    private static ArgumentSyntax Number(int value) => Argument(LiteralExpression(SyntaxKind.NumericLiteralExpression, Literal(value)));

    private static ParenthesizedExpressionSyntax PlaceExpression(ExpressionSyntax original, List<PlacedMutation> mutations)
    {
        ExpressionSyntax result = ParenthesizedExpression(original.WithoutTrivia());
        for (int i = mutations.Count - 1; i >= 0; i--)
        {
            PlacedMutation mutation = mutations[i];
            ExpressionSyntax branch = ParenthesizedExpression(((ExpressionSyntax)mutation.Replacement).WithoutTrivia())
                .WithAdditionalAnnotations(new SyntaxAnnotation(BranchAnnotationKind, Id(mutation.Id)));
            result = ConditionalExpression(IsActive(mutation), branch, result);
        }

        return ParenthesizedExpression(result)
            .WithAdditionalAnnotations(new SyntaxAnnotation(SiteAnnotationKind, Ids(mutations)))
            .WithTriviaFrom(original);
    }

    /// <summary>
    /// Changes a bool expression's value in place instead of switching between two copies of it, for expressions that
    /// declare out variables (one copy per branch would declare them twice). Only one mutant is active at a time, so
    /// <c>((x | Is(1)) &amp; !Is(2)) ^ Is(3)</c> is x, true, false or !x.
    /// </summary>
    private static ParenthesizedExpressionSyntax PlaceInPlace(ExpressionSyntax original, List<PlacedMutation> mutations)
    {
        ExpressionSyntax result = original.WithoutTrivia();
        foreach (PlacedMutation mutation in mutations)
        {
            if (mutation.Shape is not (MutationShape.AndToOr or MutationShape.OrToAnd) || result is not BinaryExpressionSyntax visited)
            {
                continue;
            }

            // The branch that only runs while the mutant is active takes the right operand without its own mutants.
            ExpressionSyntax plainRight = ParenthesizedExpression(((BinaryExpressionSyntax)mutation.Replacement).Right.WithoutTrivia());
            ExpressionSyntax right = ParenthesizedExpression(visited.Right.WithoutTrivia());
            ExpressionSyntax active = IsActive(mutation.Id);
            ExpressionSyntax inactive = PrefixUnaryExpression(SyntaxKind.LogicalNotExpression, IsActive(mutation.Id));
            (ExpressionSyntax whenTrue, ExpressionSyntax whenFalse) = mutation.Shape == MutationShape.AndToOr
                ? (BinaryExpression(SyntaxKind.LogicalOrExpression, active, right), BinaryExpression(SyntaxKind.LogicalAndExpression, active, plainRight))
                : (BinaryExpression(SyntaxKind.LogicalOrExpression, inactive, plainRight), BinaryExpression(SyntaxKind.LogicalAndExpression, inactive, right));
            result = ConditionalExpression(
                ParenthesizedExpression(visited.Left.WithoutTrivia()),
                ParenthesizedExpression(whenTrue),
                ParenthesizedExpression(whenFalse));
        }

        foreach (PlacedMutation mutation in mutations)
        {
            result = mutation.Shape switch
            {
                MutationShape.True => BinaryExpression(SyntaxKind.BitwiseOrExpression, ParenthesizedExpression(result), IsActive(mutation.Id)),
                MutationShape.False => BinaryExpression(
                    SyntaxKind.BitwiseAndExpression, ParenthesizedExpression(result), PrefixUnaryExpression(SyntaxKind.LogicalNotExpression, IsActive(mutation.Id))),
                MutationShape.Negate => BinaryExpression(SyntaxKind.ExclusiveOrExpression, ParenthesizedExpression(result), IsActive(mutation.Id)),
                _ => result,
            };
        }

        return ParenthesizedExpression(result)
            .WithAdditionalAnnotations(new SyntaxAnnotation(SiteAnnotationKind, Ids(mutations)))
            .WithTriviaFrom(original);
    }

    private static StatementSyntax PlaceStatement(StatementSyntax original, List<PlacedMutation> mutations, SyntaxNode? parent)
    {
        StatementSyntax result = original is BlockSyntax ? original.WithoutTrivia() : Block(original.WithoutTrivia());
        foreach (PlacedMutation slow in mutations.Where(m => m.Shape == MutationShape.Slow))
        {
            // using (Slow(Is(id))) { ... }
            result = Block(UsingStatement(null, InvocationExpression(s_slowMethod, ArgumentList(SingletonSeparatedList(Argument(IsActive(slow.Id))))), result));
        }

        for (int i = mutations.Count - 1; i >= 0; i--)
        {
            PlacedMutation mutation = mutations[i];
            if (mutation.Shape == MutationShape.Slow)
            {
                continue;
            }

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

    /// <summary>The fields whose reads are recorded in a placed <paramref name="member"/>.</summary>
    public static IEnumerable<FieldMutants> RecordedReads(SyntaxNode member) =>
        member.GetAnnotatedNodes(ReadAnnotationKind).SelectMany(n => n.GetAnnotations(ReadAnnotationKind)).Select(a => ParseIds(a.Data!).ToArray()).Select(ids => new FieldMutants(ids[0], ids[1]));

    /// <summary>Reads the ids stored in a site annotation.</summary>
    public static IEnumerable<int> ParseIds(string data) =>
        data.Split(',').Select(s => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
}

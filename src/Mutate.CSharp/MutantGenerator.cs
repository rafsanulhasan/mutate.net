using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using MutateNet.Core;
using MutateNet.CSharp.Equivalence;
using MutateNet.CSharp.Mutators;
using MutateNet.CSharp.Placement;
using MutateNet.CSharp.Razor;

namespace MutateNet.CSharp;

/// <summary>A mutation that passed every guard, before it gets an id.</summary>
/// <param name="Site">The original node that will be wrapped (an expression, or the statement that holds a statement expression).</param>
/// <param name="SiteReplacement">What replaces the site when the mutant is active.</param>
/// <param name="Mutated">The node the mutator changed (shown in reports).</param>
/// <param name="Replacement">The mutator's replacement for <paramref name="Mutated"/> (shown in reports).</param>
/// <param name="MutatorId">The mutator id.</param>
/// <param name="Description">Human-readable description.</param>
/// <param name="Suppressed">True when an inline comment disables this mutator here.</param>
/// <param name="Shape">How the mutant is placed: by switching the site, or by changing its value in place.</param>
/// <param name="RazorSpan">Where the mutated code is in the <c>.razor</c> or <c>.cshtml</c> file, for a tree Razor generated.</param>
/// <param name="Shown">The replacement as reports show it; null shows the code.</param>
/// <param name="AlsoRemoved">Other statements that do not run while the mutant is active; null for none.</param>
internal sealed record GeneratedMutation(
    SyntaxNode Site,
    SyntaxNode SiteReplacement,
    SyntaxNode Mutated,
    SyntaxNode Replacement,
    string MutatorId,
    string Description,
    bool Suppressed,
    MutationShape Shape = MutationShape.Replace,
    TextSpan? RazorSpan = null,
    string? Shown = null,
    IReadOnlyList<SyntaxNode>? AlsoRemoved = null);

/// <summary>A mutation an equivalent-mutant filter dropped, with the filter's id.</summary>
internal sealed record FilteredMutation(GeneratedMutation Mutation, string FilterId);

/// <summary>Walks one syntax tree once and returns every mutation that can be placed, in source order.</summary>
internal static partial class MutantGenerator
{
    /// <summary>
    /// Generates the mutations of <paramref name="tree"/>. With <paramref name="razor"/>, the tree is Razor's output for that
    /// file: only code written in the file and the markup it renders are mutated. With <paramref name="equivalent"/>, mutations an enabled
    /// equivalent-mutant filter (<paramref name="isFilterEnabled"/>) proves equivalent go there instead of the result.
    /// </summary>
    public static List<GeneratedMutation> Generate(
        SyntaxTree tree,
        SemanticModel model,
        MutatorCatalog catalog,
        Func<string, bool> isMutatorEnabled,
        List<FilteredMutation>? equivalent,
        Func<string, bool> isFilterEnabled,
        RazorDocument? razor,
        CancellationToken cancellationToken)
    {
        var result = new List<GeneratedMutation>();
        var buffer = new List<MutationCandidate>(4);
        SyntaxNode root = tree.GetRoot(cancellationToken);
        Dictionary<int, string[]?> suppressions = razor is null ? ReadSuppressions(root, tree) : ReadSuppressions(razor);
        var markup = new List<(MutationCandidate Candidate, TextSpan Span)>();

        // A mutator none of whose ids is on (an opt-in one, under the default profile) is not asked at all.
        HashSet<IMutator> active = [.. catalog.Mutators.Where(m => m.Descriptors.Any(d => isMutatorEnabled(d.Id)))];

        foreach (SyntaxNode node in root.DescendantNodes())
        {
            Placeability? placeable = null; // node-level guards, computed once and only when a mutator proposes something

            foreach (IMutator mutator in catalog.For(node.Kind()))
            {
                if (!active.Contains(mutator))
                {
                    continue;
                }

                buffer.Clear();
                markup.Clear();
                if (razor is not null && mutator is IRazorMutator markupMutator)
                {
                    markupMutator.Mutate(node, razor, model, markup, cancellationToken);
                    buffer.AddRange(markup.Select(m => m.Candidate));
                }
                else
                {
                    mutator.Mutate(node, model, buffer, cancellationToken);
                }

                for (int i = 0; i < buffer.Count; i++)
                {
                    MutationCandidate candidate = buffer[i];
                    if (!isMutatorEnabled(candidate.MutatorId))
                    {
                        continue;
                    }

                    TextSpan? razorSpan = null;
                    if (razor is not null && (razorSpan = markup.Count > 0 ? markup[i].Span : razor.Map(candidate.Original)) is null)
                    {
                        continue; // generated plumbing
                    }

                    // Most mutators replace the node they were called for; a few (conditions, bodies) replace a part of it.
                    Placeability placeability;
                    if (candidate.Original == node)
                    {
                        placeability = placeable ??= GetPlaceability(node, model, cancellationToken);
                        if (placeability == Placeability.No)
                        {
                            break;
                        }
                    }
                    else
                    {
                        placeability = GetPlaceability(candidate.Original, model, cancellationToken);
                        if (placeability == Placeability.No)
                        {
                            continue;
                        }
                    }

                    if (candidate.AlsoRemoved is { } others && others.Any(PlacementGuards.DeclaresVariables))
                    {
                        continue; // what follows may read the variable
                    }

                    MutationShape shape = MutationShape.Replace;
                    if (placeability == Placeability.InPlaceOnly && (shape = InPlaceShape(candidate, model, cancellationToken)) == MutationShape.Replace)
                    {
                        continue;
                    }

                    if (TryCreate(candidate, mutator.RequiresTypeCheck && shape == MutationShape.Replace, model, cancellationToken) is { } created)
                    {
                        GeneratedMutation generated = (shape == MutationShape.Replace ? created : created with { Shape = shape }) with { RazorSpan = razorSpan, Shown = candidate.Shown, AlsoRemoved = candidate.AlsoRemoved };
                        if (equivalent is not null
                            && EquivalentMutantFilters.Match(candidate, model, isFilterEnabled, cancellationToken) is { } filterId)
                        {
                            equivalent.Add(new(generated, filterId));
                            continue;
                        }

                        bool suppressed = razor is null
                            ? IsSuppressed(suppressions, tree, node, candidate.MutatorId)
                            : IsSuppressed(suppressions, razor.Text.Lines.GetLinePosition(razorSpan!.Value.Start).Line, candidate.MutatorId);
                        result.Add(suppressed ? generated with { Suppressed = true } : generated);
                    }
                }
            }
        }

        return result;
    }

    private enum Placeability
    {
        No,
        Yes,

        /// <summary>The node declares out variables: switching it would declare them twice, but its value can change in place.</summary>
        InPlaceOnly,
    }

    private static Placeability GetPlaceability(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
    {
        if (PlacementGuards.IsInConstantContext(node) || PlacementGuards.IsInExpressionTree(node, model, cancellationToken))
        {
            return Placeability.No;
        }

        if (!DeclaresOutsideItsScope(node))
        {
            return Placeability.Yes;
        }

        return node is ExpressionSyntax && PlacementGuards.DeclaresOnlyOutVariables(node) ? Placeability.InPlaceOnly : Placeability.No;
    }

    /// <summary>
    /// The in-place form of a mutant on a bool expression that declares out variables, or <see cref="MutationShape.Replace"/>
    /// when it has none: a condition becoming true, false or its negation is a function of the value the expression
    /// still computes once, and "A &amp;&amp; B" ↔ "A || B" keeps A, the part that declares, in one place.
    /// </summary>
    private static MutationShape InPlaceShape(MutationCandidate candidate, SemanticModel model, CancellationToken cancellationToken)
    {
        if (candidate.Original is not ExpressionSyntax original
            || model.GetTypeInfo(original, cancellationToken).Type?.SpecialType != SpecialType.System_Boolean)
        {
            return MutationShape.Replace;
        }

        return candidate.MutatorId switch
        {
            "conditional.to-true" => MutationShape.True,
            "conditional.to-false" => MutationShape.False,
            "conditional.negate" or "logic.remove-not" or "eq.eq-to-ne" or "eq.ne-to-eq" => MutationShape.Negate,
            "logic.and-to-or" when original is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalAndExpression } and
                && CanSwapOperator(and) => MutationShape.AndToOr,
            "logic.or-to-and" when original is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalOrExpression } or
                && CanSwapOperator(or) => MutationShape.OrToAnd,
            _ => MutationShape.Replace,
        };
    }

    /// <summary>
    /// True when <c>&amp;&amp;</c> and <c>||</c> can swap in place: the right operand declares nothing, and it reads no
    /// out variable that the left operand assigns only on some paths (<c>a || !d.TryGetValue(k, out v)</c>: after the
    /// swap, the right operand would run when the call did not).
    /// </summary>
    private static bool CanSwapOperator(BinaryExpressionSyntax binary)
    {
        if (PlacementGuards.DeclaresVariables(binary.Right))
        {
            return false;
        }

        HashSet<string> read = [.. binary.Right.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Select(n => n.Identifier.ValueText)];
        return !binary.Left.DescendantNodes().OfType<SingleVariableDesignationSyntax>().Any(designation => read.Contains(designation.Identifier.ValueText)
            && designation.Ancestors().TakeWhile(node => node != binary).Any(node =>
                node is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalAndExpression or (int)SyntaxKind.LogicalOrExpression or (int)SyntaxKind.CoalesceExpression }
                    or ConditionalExpressionSyntax or ConditionalAccessExpressionSyntax));
    }

    /// <summary>
    /// True when switching the node would put a declaration in two branches, or hide it from code that follows. A
    /// block keeps its declarations in its own scope, and so do a switch's arms and sections and the body of a
    /// lock: only the expression in front can leak one.
    /// </summary>
    private static bool DeclaresOutsideItsScope(SyntaxNode node) => node switch
    {
        BlockSyntax => false,
        SwitchExpressionSyntax switchExpression => PlacementGuards.DeclaresVariables(switchExpression.GoverningExpression),
        SwitchStatementSyntax switchStatement => PlacementGuards.DeclaresVariables(switchStatement.Expression),
        LockStatementSyntax lockStatement => PlacementGuards.DeclaresVariables(lockStatement.Expression),
        _ => PlacementGuards.DeclaresVariables(node),
    };

    private static GeneratedMutation? TryCreate(MutationCandidate candidate, bool requiresTypeCheck, SemanticModel model, CancellationToken cancellationToken)
    {
        switch (candidate.Original)
        {
            case StatementSyntax:
                return new(candidate.Original, candidate.Replacement, candidate.Original, candidate.Replacement, candidate.MutatorId, candidate.Description, false,
                    candidate.MutatorId == Mutators.Property.PerformanceMutator.SlowId ? MutationShape.Slow : MutationShape.Replace);

            case ExpressionSyntax expression:
                // The part of a conditional access after ?. (.Any() in xs?.Any()) has no receiver of its own: it can
                // be neither bound on its own nor wrapped in a conditional.
                if (HasDetachedBinding(expression))
                {
                    return null;
                }

                if (requiresTypeCheck && !HasSameType(expression, (ExpressionSyntax)candidate.Replacement, model, cancellationToken))
                {
                    return null;
                }

                if (expression.Parent is ExpressionStatementSyntax statement)
                {
                    // x += 1; cannot become a conditional expression statement, so the whole statement switches.
                    StatementSyntax siteReplacement = statement.WithExpression((ExpressionSyntax)candidate.Replacement).WithoutTrivia();
                    return new(statement, siteReplacement, expression, candidate.Replacement, candidate.MutatorId, candidate.Description, false);
                }

                if (candidate.MutatorId == Mutators.Store.DispatchMutator.SkipId)
                {
                    // In a lambda that returns a value (dynamic) or an expression body that does, there is no statement to skip.
                    return PlacementGuards.CanDiscardValue(expression, model, cancellationToken)
                        ? new(expression, candidate.Replacement, expression, candidate.Replacement, candidate.MutatorId, candidate.Description, false, MutationShape.SkipCall)
                        : null;
                }

                // void Post() => Interlocked.Increment(ref _posted); and set => this.RaiseAndSetIfChanged(ref _name, value); are
                // how such code is written, so these go there too. A call that has no value itself has no place there.
                if ((candidate.MutatorId.StartsWith("property.parallel.", StringComparison.Ordinal)
                        || (candidate.MutatorId.Split('.')[0] is "rx" or "reactiveui" && model.GetTypeInfo(expression, cancellationToken).Type?.SpecialType != SpecialType.System_Void))
                    && PlacementGuards.CanDiscardValue(expression, model, cancellationToken))
                {
                    return new(expression, candidate.Replacement, expression, candidate.Replacement, candidate.MutatorId, candidate.Description, false, MutationShape.Discard);
                }

                return PlacementGuards.CanPlaceAsExpression(expression, model, cancellationToken)
                    ? new(expression, candidate.Replacement, expression, candidate.Replacement, candidate.MutatorId, candidate.Description, false)
                    : null;

            default:
                return null;
        }
    }

    /// <summary>True when the expression holds a .member or [index] binding whose ?. lies outside it.</summary>
    private static bool HasDetachedBinding(ExpressionSyntax expression)
    {
        return expression.DescendantNodesAndSelf().Where(n => n is MemberBindingExpressionSyntax or ElementBindingExpressionSyntax)
            .Any(binding => !expression.DescendantNodesAndSelf().OfType<ConditionalAccessExpressionSyntax>().Any(access => access.WhenNotNull.Span.Contains(binding.Span)));
    }

    /// <summary>
    /// Binds the replacement speculatively at the original's position and requires the same type, so the
    /// mutant compiles and the conditional that holds it has one type. Error types fail the check.
    /// </summary>
    private static bool HasSameType(ExpressionSyntax original, ExpressionSyntax replacement, SemanticModel model, CancellationToken cancellationToken)
    {
        ITypeSymbol? originalType = model.GetTypeInfo(original, cancellationToken).Type;
        ITypeSymbol? replacementType = model.GetSpeculativeTypeInfo(original.SpanStart, replacement, SpeculativeBindingOption.BindAsExpression).Type;
        if (replacementType is null or IErrorTypeSymbol || !SymbolEqualityComparer.Default.Equals(originalType, replacementType))
        {
            return false;
        }

        // Error recovery can still report a plausible type for a call or operator that does not resolve
        // (xs.All() with no predicate is "bool"), so those must bind to a real symbol too.
        SymbolInfo symbol = model.GetSpeculativeSymbolInfo(original.SpanStart, replacement, SpeculativeBindingOption.BindAsExpression);
        return symbol.Symbol is not null || symbol.CandidateReason == CandidateReason.None;
    }

    // Inline control: "// mutate-disable-next-line [ids or group.* ...] [-- reason]".
    [GeneratedRegex(@"^//\s*mutate-disable-next-line\b(?<ids>[^\r\n]*?)(?:--.*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex SuppressionPattern();

    /// <summary>Maps a (0-based) line to the mutator patterns disabled on it; null means all mutators.</summary>
    internal static Dictionary<int, string[]?> ReadSuppressions(SyntaxNode root, SyntaxTree tree)
    {
        var map = new Dictionary<int, string[]?>();
        foreach (SyntaxTrivia trivia in root.DescendantTrivia())
        {
            if (!trivia.IsKind(SyntaxKind.SingleLineCommentTrivia))
            {
                continue;
            }

            Match match = SuppressionPattern().Match(trivia.ToString());
            if (!match.Success)
            {
                continue;
            }

            string[] ids = match.Groups["ids"].Value.Split([' ', ',', '\t'], StringSplitOptions.RemoveEmptyEntries);
            int line = tree.GetLineSpan(trivia.Span).StartLinePosition.Line + 1;
            map[line] = ids.Length == 0 ? null : ids;
        }

        return map;
    }

    // The same in a .razor or .cshtml file: a C# comment in @code, or "@* mutate-disable-next-line ... *@" in markup.
    [GeneratedRegex(@"^\s*(?://|@\*)\s*mutate-disable-next-line\b(?<ids>.*?)(?:--.*)?(?:\*@\s*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex RazorSuppressionPattern();

    private static Dictionary<int, string[]?> ReadSuppressions(RazorDocument razor)
    {
        var map = new Dictionary<int, string[]?>();
        foreach (TextLine line in razor.Text.Lines)
        {
            Match match = RazorSuppressionPattern().Match(line.ToString());
            if (match.Success)
            {
                string[] ids = match.Groups["ids"].Value.Split([' ', ',', '\t'], StringSplitOptions.RemoveEmptyEntries);
                map[line.LineNumber + 1] = ids.Length == 0 ? null : ids;
            }
        }

        return map;
    }

    internal static bool IsSuppressed(Dictionary<int, string[]?> suppressions, SyntaxTree tree, SyntaxNode node, string mutatorId) =>
        suppressions.Count > 0 && IsSuppressed(suppressions, tree.GetLineSpan(node.Span).StartLinePosition.Line, mutatorId);

    private static bool IsSuppressed(Dictionary<int, string[]?> suppressions, int line, string mutatorId) =>
        suppressions.TryGetValue(line, out string[]? patterns)
        && (patterns is null || patterns.Any(p => MutatorPattern.Matches(p, mutatorId)));
}

/// <summary>Matches mutator ids against patterns: an exact id, <c>group.*</c>, or <c>*</c>.</summary>
internal static class MutatorPattern
{
    public static bool Matches(string pattern, string mutatorId) => MutatorProfiles.Matches(pattern, mutatorId);
}

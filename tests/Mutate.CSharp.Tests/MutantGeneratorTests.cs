using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using MutateNet.CSharp.Mutators;
using NSubstitute;

namespace MutateNet.CSharp.Tests;

/// <summary>Which of the mutations the mutators propose are kept.</summary>
public sealed class MutantGeneratorTests
{
    [Fact]
    public void Turning_one_mutant_of_a_mutator_off_leaves_its_others()
    {
        CSharpMutationResult result = TestCompiler.Mutate(
            "public static class C { public static bool Less(int a, int b) => a < b; }", new MutationFilter { ExcludeMutators = ["rel.lt-to-le"] });

        Assert.Equal(["rel.lt-to-ge: a < b => a >= b"], MutantList.Of(result));
    }

    [Fact]
    public void And_and_or_are_swapped_unless_the_right_side_reads_what_the_left_may_not_have_set() => MutantList.Check(
        """
        using System.Collections.Generic;
        public static class C
        {
            static bool F(int a, bool b) => b;
            public static object[] M(Dictionary<int, int> d, Dictionary<int, int>? e, bool a, bool b) =>
            [
                (a || d.TryGetValue(1, out var x1)) && b, (a && d.TryGetValue(2, out var x2)) || b, (d.TryGetValue(3, out var x3) == a) && F(x3, b),
                (d.TryGetValue(4, out var x4) & a) || F(x4, b), (e?.TryGetValue(5, out var x5) ?? a) || b, (a ? d.TryGetValue(6, out var x6) : b) && b,
                (a && d.TryGetValue(10, out var x10)) && F(x10, b),
            ];
            public static bool Both(Dictionary<int, int> d, bool a, bool b) => d.TryGetValue(11, out var x11) && (a || d.TryGetValue(12, out var x12)) && F(x11, b) && F(1, d.TryGetValue(13, out var x13) && F(x13, a));
            public static bool Read(Dictionary<int, int> d, bool a, bool b) { int y = 0; return (a || d.TryGetValue(7, out y)) && F(y, b); }
            public static bool Same(Dictionary<int, int> d, bool a, bool b) { if ((d.TryGetValue(8, out var z) || a) && F(1, b)) { return z > 1; } return a; }
            public static bool Maybe(Dictionary<int, int> d, bool a, bool b) { if ((a || d.TryGetValue(9, out var w)) && b) { return a; } w = 1; return F(w, a) && b; }
        }
        """,
        ["logic."],
        [],
        """
        logic.and-to-or: (a || d.TryGetValue(1, out var x1)) && b => (a || d.TryGetValue(1, out var x1)) || b
        logic.or-to-and: (a && d.TryGetValue(2, out var x2)) || b => (a && d.TryGetValue(2, out var x2)) && b
        logic.and-to-or: (d.TryGetValue(3, out var x3) == a) && F(x3, b) => (d.TryGetValue(3, out var x3) == a) || F(x3, b)
        logic.or-to-and: (d.TryGetValue(4, out var x4) & a) || F(x4, b) => (d.TryGetValue(4, out var x4) & a) && F(x4, b)
        logic.or-to-and: (e?.TryGetValue(5, out var x5) ?? a) || b => (e?.TryGetValue(5, out var x5) ?? a) && b
        logic.and-to-or: (a ? d.TryGetValue(6, out var x6) : b) && b => (a ? d.TryGetValue(6, out var x6) : b) || b
        logic.and-to-or: d.TryGetValue(13, out var x13) && F(x13, a) => d.TryGetValue(13, out var x13) || F(x13, a)
        logic.and-to-or: (a || d.TryGetValue(7, out y)) && F(y, b) => (a || d.TryGetValue(7, out y)) || F(y, b)
        logic.or-to-and: a || d.TryGetValue(7, out y) => a && d.TryGetValue(7, out y)
        logic.and-to-or: (d.TryGetValue(8, out var z) || a) && F(1, b) => (d.TryGetValue(8, out var z) || a) || F(1, b)
        logic.or-to-and: d.TryGetValue(8, out var z) || a => d.TryGetValue(8, out var z) && a
        logic.and-to-or: (a || d.TryGetValue(9, out var w)) && b => (a || d.TryGetValue(9, out var w)) || b
        logic.and-to-or: F(w, a) && b => F(w, a) || b
        """);

    /// <summary>What the generator keeps of <paramref name="proposals"/>, which one mutator makes of the first expression body of <c>M</c>.</summary>
    private static (List<GeneratedMutation> Kept, List<FilteredMutation> Equivalent, IMutator Mutator) Generate(string body, (string Id, string Replacement, bool Declares)[] proposals, params string[] disabled)
    {
        CSharpCompilation compilation = TestCompiler.Compile("public static class C { public static bool M(int a, bool b) => " + body + "; }");
        SyntaxTree tree = compilation.SyntaxTrees[0];
        var mutator = Substitute.For<IMutator>();
        mutator.Descriptors.Returns([.. proposals.Select(p => new MutatorDescriptor(p.Id, "test", ""))]);
        mutator.Kinds.Returns([SyntaxKind.ArrowExpressionClause]);
        mutator.WhenForAnyArgs(m => m.Mutate(null!, null!, null!, TestContext.Current.CancellationToken)).Do(call =>
        {
            ExpressionSyntax original = call.Arg<SyntaxNode>().ShouldBeOfType<ArrowExpressionClauseSyntax>().Expression;
            call.Arg<List<MutationCandidate>>().AddRange(proposals.Select(p => new MutationCandidate(original, SyntaxFactory.ParseExpression(p.Replacement), p.Id, "")
            {
                AlsoRemoved = p.Declares ? [SyntaxFactory.ParseStatement("int declared = 1;")] : null,
            }));
        });
        List<FilteredMutation> equivalent = [];
        List<GeneratedMutation> kept = MutantGenerator.Generate(
            tree, compilation.GetSemanticModel(tree), new MutatorCatalog([mutator]), id => !disabled.Contains(id), equivalent, _ => true, null, TestContext.Current.CancellationToken);
        return (kept, equivalent, mutator);
    }

    [Theory]
    [InlineData("a > 1", "test.off", "b", false)] // turned off
    [InlineData("a > 1", "test.declares", "b", true)] // takes a declaration away that others may read
    [InlineData("int.TryParse(\"1\", out int n)", "test.no-place", "b", false)] // cannot be placed where a variable is declared
    public void A_mutation_that_is_not_kept_does_not_stop_the_next_one(string body, string first, string replacement, bool declares)
    {
        List<GeneratedMutation> kept = Generate(body, [(first, replacement, declares), ("conditional.to-false", "false", false)], "test.off").Kept;

        kept.Select(m => m.MutatorId).ShouldBe(["conditional.to-false"]);
    }

    [Fact]
    public void An_equivalent_mutation_does_not_stop_the_next_one()
    {
        (List<GeneratedMutation> kept, List<FilteredMutation> equivalent, _) = Generate("1 > 0", [("test.same", "2 > 0", false), ("test.other", "a > 2", false)]);

        Assert.Multiple(
            () => equivalent.Select(m => m.Mutation.MutatorId).ShouldBe(["test.same"]),
            () => kept.Select(m => m.MutatorId).ShouldBe(["test.other"]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_mutator_with_nothing_turned_on_is_not_asked(bool on)
    {
        IMutator mutator = Generate("a > 1", [("test.one", "b", false)], on ? [] : ["test.one"]).Mutator;

        mutator.ReceivedWithAnyArgs(on ? 1 : 0).Mutate(null!, null!, null!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void A_comment_in_code_that_is_not_compiled_turns_nothing_off()
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText("// mutate-disable-next-line\nclass A;\n#if NEVER\n// mutate-disable-next-line\n#endif\n", cancellationToken: TestContext.Current.CancellationToken);

        MutantGenerator.ReadSuppressions(tree.GetRoot(TestContext.Current.CancellationToken), tree).Keys.ShouldBe([1]);
    }
}

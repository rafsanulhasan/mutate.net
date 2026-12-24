using MutateNet.Core;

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
}

using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

public sealed class MutatorTests
{
    private static string[] MutatorIds(string body, string returnType = "int", string parameters = "int a, int b") =>
        [.. TestCompiler.Mutate($$"""
            using System;
            using System.Linq;
            using System.Collections.Generic;
            public static class C
            {
                public static {{returnType}} M({{parameters}}) { {{body}} }
            }
            """).Mutants.Select(m => m.MutatorId).Where(id => id != "block.remove")]; // every non-empty body gets one

    [Theory]
    [InlineData("return a + b;", "arith.plus-to-minus")]
    [InlineData("return a - b;", "arith.minus-to-plus")]
    [InlineData("return a * b;", "arith.mul-to-div")]
    [InlineData("return a / b;", "arith.div-to-mul")]
    [InlineData("return a % b;", "arith.mod-to-mul")]
    [InlineData("return a << b;", "bit.shl-to-shr")]
    [InlineData("return a & b;", "bit.and-to-or")]
    public void Arithmetic_and_bitwise_operators_are_swapped(string body, string expected) =>
        Assert.Equal([expected], MutatorIds(body));

    [Theory]
    [InlineData("return a < b;", new[] { "rel.lt-to-le", "rel.lt-to-ge" })]
    [InlineData("return a >= b;", new[] { "rel.ge-to-gt", "rel.ge-to-lt" })]
    [InlineData("return a == b;", new[] { "eq.eq-to-ne" })]
    [InlineData("return a != b;", new[] { "eq.ne-to-eq" })]
    public void Relational_operators_get_boundary_and_negation_mutants(string body, string[] expected) =>
        Assert.Equal(expected, MutatorIds(body, "bool"));

    [Fact]
    public void Logical_operators_and_negation_are_mutated() =>
        Assert.Equal(["logic.and-to-or", "logic.remove-not"], MutatorIds("return x && !y;", "bool", "bool x, bool y"));

    [Fact]
    public void String_concatenation_is_not_turned_into_subtraction() =>
        Assert.DoesNotContain("arith.plus-to-minus", MutatorIds("return s + \"x\";", "string", "string s"));

    [Fact]
    public void String_literals_are_emptied_and_empty_strings_filled() =>
        Assert.Equal(["string.to-empty", "string.empty-to-filled"], MutatorIds("return s == null ? \"none\" : \"\";", "string", "string? s").Where(id => id.StartsWith("string.", StringComparison.Ordinal)));

    [Fact]
    public void Null_coalescing_is_mutated_only_when_types_match()
    {
        // a ?? b where a is int? and b is int: "a" alone has another type, so only the right operand survives.
        Assert.Equal(["null.coalesce-right"], MutatorIds("return a ?? b;", "int", "int? a, int b"));
        Assert.Equal(["null.coalesce-left", "null.coalesce-right", "null.coalesce-swap"], MutatorIds("return a ?? b;", "string", "string? a, string b"));
    }

    [Fact]
    public void The_call_after_a_conditional_access_is_skipped_without_crashing() =>
        // .Select(...).First() in xs?.Select(...).First() starts at the ?. binding; binding it alone crashed the type check.
        Assert.DoesNotContain("linq.first-to-last", MutatorIds("return xs?.Select(x => x).First() ?? 0;", "int", "IEnumerable<int>? xs"));

    [Fact]
    public void Linq_operators_are_swapped() =>
        Assert.Equal(["linq.first-to-last", "linq.first-to-firstordefault"], MutatorIds("return xs.First();", "int", "IEnumerable<int> xs"));

    [Fact]
    public void Linq_swaps_without_a_matching_overload_are_dropped() =>
        // Any() has no parameterless All() counterpart.
        Assert.Empty(MutatorIds("return xs.Any();", "bool", "IEnumerable<int> xs"));

    [Fact]
    public void Compound_assignments_and_increments_are_mutated() =>
        Assert.Equal(
            ["statement.remove-expression", "assign.add-to-sub", "statement.remove-expression", "unary.postinc-to-postdec"],
            MutatorIds("a += b; a++; return a;"));

    [Fact]
    public void Void_calls_are_removed_and_loop_jumps_swapped() =>
        Assert.Equal(
            ["statement.remove-void-call", "statement.break-to-continue", "statement.remove-break"],
            MutatorIds("foreach (var x in xs) { Console.WriteLine(x); break; } return 0;", "int", "int[] xs")
                .Where(id => id.StartsWith("statement.", StringComparison.Ordinal)));

    [Fact]
    public void Constant_contexts_are_not_mutated()
    {
        var result = TestCompiler.Mutate("""
            using System;
            using System.ComponentModel;
            public static class C
            {
                private const int Limit = 1 + 2;
                public enum E { A = 1 << 2 }
                [Description("text")]
                public static int M(int x = 4 - 1)
                {
                    const string s = "local";
                    switch (x) { case 1 + 1: return 0; }
                    return x is > 3 and < 10 ? 1 : 2;
                }
            }
            """);

        // Only the is-expression and the condition as a whole, and the body, may change: never a constant inside.
        Assert.All(result.Mutants, m => Assert.Matches(@"^(block|conditional|pattern)\.", m.MutatorId));
        Assert.DoesNotContain(result.Mutants, m => m.OriginalText.Contains("1 + 2", StringComparison.Ordinal) || m.OriginalText == "\"text\"");
    }

    [Fact]
    public void Expressions_that_declare_variables_are_not_wrapped()
    {
        var result = TestCompiler.Mutate("""
            public static class C
            {
                public static bool M(string s) => int.TryParse(s, out var v) && v > 0;
            }
            """);
        Assert.DoesNotContain(result.Mutants, m => m.MutatorId == "logic.and-to-or");
        Assert.Contains(result.Mutants, m => m.MutatorId == "rel.gt-to-ge");
    }

    [Fact]
    public void Event_subscriptions_are_not_mutated() =>
        Assert.DoesNotContain(TestCompiler.Mutate("""
            using System;
            public sealed class C
            {
                public event EventHandler? Changed;
                public void M(EventHandler h) { Changed += h; }
            }
            """).Mutants, m => m.MutatorId.StartsWith("assign.", StringComparison.Ordinal));

    [Fact]
    public void Expression_trees_are_not_mutated() =>
        Assert.Empty(TestCompiler.Mutate("""
            using System;
            using System.Linq.Expressions;
            public static class C
            {
                public static Expression<Func<int, bool>> M() => x => x > 1;
            }
            """).Mutants);

    [Fact]
    public void Excluded_mutators_and_groups_are_skipped()
    {
        var filter = new MutationFilter { ExcludeMutators = ["rel.*", "arith.plus-to-minus"] };
        var ids = TestCompiler.Mutate("""
            public static class C { public static bool M(int a, int b) => a + b > a - b; }
            """, filter).Mutants.Select(m => m.MutatorId);
        Assert.Equal(["arith.minus-to-plus"], ids);
    }

    [Fact]
    public void Suppression_comments_ignore_the_next_line()
    {
        var mutants = TestCompiler.Mutate("""
            public static class C
            {
                public static int M(int a, int b)
                {
                    // mutate-disable-next-line arith.* -- overflow is checked elsewhere
                    int sum = a + b;
                    return sum - a;
                }
            }
            """).Mutants;
        Assert.Equal(MutantStatus.Ignored, mutants.Single(m => m.MutatorId == "arith.plus-to-minus").Status);
        Assert.Equal(MutantStatus.Pending, mutants.Single(m => m.MutatorId == "arith.minus-to-plus").Status);
    }
}

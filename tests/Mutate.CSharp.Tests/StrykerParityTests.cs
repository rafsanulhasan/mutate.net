using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>The mutators that bring mutate.net level with Stryker.NET: conditions, bodies, statements, patterns, initializers, method swaps.</summary>
public sealed class StrykerParityTests
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Text;

        namespace Sample;

        public static class P
        {
            public static int Max(int a, int b)
            {
                if (a > b)
                {
                    return a;
                }

                return b;
            }

            public static int SumBelow(int n)
            {
                int sum = 0;
                for (int i = 0; i < n; i++)
                {
                    sum += i;
                }

                return sum;
            }

            public static bool IsMissing(string? s) => s is null;

            public static bool IsSmall(int x) => x is > 0 and < 10;

            public static int Count() => new List<int> { 1, 2, 3 }.Count;

            public static bool Starts(string s) => s.StartsWith("a", StringComparison.Ordinal);

            public static double Down(double d) => Math.Floor(d);

            public static string Describe(int a)
            {
                var builder = new StringBuilder();
                builder.Append((string)$"value {a}"); // a string, not a StringBuilder handler
                return builder.ToString();
            }

            public static int Check(int a)
            {
                if (a < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(a));
                }

                return a;
            }

            public static IEnumerable<int> Twice(int a)
            {
                yield return a;
                yield return a;
            }

            public static int Distinct(int[] xs) => xs.Distinct().Count();
        }
        """;

    private static int Id(CSharpMutationResult result, string mutatorId, int line) =>
        result.Mutants.Single(m => m.MutatorId == mutatorId && m.Location.StartLine == line).Id;

    [Fact]
    public void Every_new_mutant_compiles_into_one_assembly_without_rollback()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);
        Assert.Empty(result.UnresolvedErrors);
        Assert.Equal(0, result.RollbackRounds);
        string[] ids = [.. result.Mutants.Select(m => m.MutatorId).Distinct()];
        Assert.Superset(
            new HashSet<string>
            {
                "conditional.to-true", "conditional.to-false", "conditional.negate", "block.remove",
                "pattern.negate", "pattern.and-to-or", "initializer.collection-to-empty",
                "string.startswith-to-endswith", "math.floor-to-ceiling", "string.interpolated-to-empty",
                "statement.remove-throw", "statement.remove-expression", "linq.remove-distinct",
            },
            new HashSet<string>(ids));
    }

    [Fact]
    public void Conditions_become_true_false_and_their_negation()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(1, assembly.Call(Id(result, "conditional.to-true", 12), "Sample.P", "Max", 1, 5));
        Assert.Equal(1, assembly.Call(Id(result, "conditional.to-false", 12), "Sample.P", "Max", 5, 1));
        Assert.Equal(1, assembly.Call(Id(result, "conditional.negate", 12), "Sample.P", "Max", 5, 1));
        Assert.Equal(5, assembly.Call(0, "Sample.P", "Max", 5, 1));
    }

    [Fact]
    public void For_loop_conditions_and_incrementors_are_mutated()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(6, assembly.Call(0, "Sample.P", "SumBelow", 4));
        Assert.Equal(10, assembly.Call(Id(result, "rel.lt-to-le", 23), "Sample.P", "SumBelow", 4));
        Assert.Contains(result.Mutants, m => m.MutatorId == "unary.postinc-to-postdec" && m.Location.StartLine == 23);
        Assert.Equal(0, assembly.Call(Id(result, "statement.remove-expression", 25), "Sample.P", "SumBelow", 4));
    }

    [Fact]
    public void Bodies_are_emptied_or_return_default()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(0, assembly.Call(Id(result, "block.remove", 11), "Sample.P", "Max", 5, 1));
        Assert.Equal("", assembly.Call(Id(result, "string.interpolated-to-empty", 44), "Sample.P", "Describe", 3));
        Assert.Equal("value 3", assembly.Call(0, "Sample.P", "Describe", 3));
        // An iterator runs when enumerated, so the mutant has to stay active while it is.
        var twice = (IEnumerable<int>)assembly.Call(0, "Sample.P", "Twice", 7)!;
        assembly.Activate(Id(result, "block.remove", 59));
        Assert.Empty(twice);
        assembly.Activate(0);
        Assert.Equal([7, 7], twice);
    }

    [Fact]
    public void Patterns_initializers_and_method_swaps_change_behavior()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(false, assembly.Call(Id(result, "pattern.negate", 31), "Sample.P", "IsMissing", [null]));
        Assert.Equal(true, assembly.Call(Id(result, "pattern.and-to-or", 33), "Sample.P", "IsSmall", 20));
        Assert.Equal(0, assembly.Call(Id(result, "initializer.collection-to-empty", 35), "Sample.P", "Count"));
        Assert.Equal(false, assembly.Call(Id(result, "string.startswith-to-endswith", 37), "Sample.P", "Starts", "ab"));
        Assert.Equal(2.0, assembly.Call(Id(result, "math.floor-to-ceiling", 39), "Sample.P", "Down", 1.5));
        Assert.Equal(3, assembly.Call(Id(result, "linq.remove-distinct", 64), "Sample.P", "Distinct", new[] { 1, 1, 2 }));
    }

    [Fact]
    public void A_guard_throw_can_be_removed()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(-1, assembly.Call(Id(result, "statement.remove-throw", 52), "Sample.P", "Check", -1));
    }

    [Fact]
    public void Removals_that_would_leave_a_variable_unassigned_are_not_proposed() =>
        Assert.DoesNotContain(TestCompiler.Mutate("""
            public static class C
            {
                public static int M(int a)
                {
                    int x;
                    x = a;
                    return x;
                }
            }
            """).Mutants, m => m.MutatorId == "statement.remove-expression");

    [Fact]
    public void Only_the_mutant_that_breaks_definite_assignment_is_rolled_back()
    {
        // "if (false)" skips the call that assigns v, so "return v" reads it unassigned; the other mutants of M
        // compile on their own and stay.
        CSharpMutationResult result = TestCompiler.Mutate("""
            public static class C
            {
                private static bool TryGet(int a, out int v) { v = a; return a > 0; }

                public static int M(int a)
                {
                    int v;
                    if (!TryGet(a + 1, out v))
                    {
                        return -1;
                    }

                    return v;
                }
            }
            """);
        Assert.Empty(result.UnresolvedErrors);
        Mutant toFalse = result.Mutants.Single(m => m.MutatorId == "conditional.to-false" && m.Location.StartLine == 8);
        Assert.Equal(MutantStatus.CompileError, toFalse.Status);
        Assert.StartsWith("CS0165", toFalse.StatusReason, StringComparison.Ordinal);
        Assert.Equal(MutantStatus.Pending, result.Mutants.Single(m => m.MutatorId == "arith.plus-to-minus").Status);
        Assert.Equal(MutantStatus.Pending, result.Mutants.Single(m => m.MutatorId == "conditional.to-true" && m.Location.StartLine == 8).Status);
        Assert.Equal(MutantStatus.Pending, result.Mutants.Single(m => m.MutatorId == "block.remove" && m.Location.StartLine == 6).Status);
    }
}

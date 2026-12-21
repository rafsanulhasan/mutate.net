using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>Mutants Stryker.NET makes that mutate.net used to skip: relational patterns, switches, collections, yields.</summary>
public sealed class StrykerGapTests
{
    private const string Source = """
        using System.Collections.Generic;

        namespace Sample;

        public static class G
        {
            public static string Sign(int v) => v switch
            {
                > 0 => "positive",
                _ => "other",
            };

            public static int Bucket(int v)
            {
                switch (v)
                {
                    case >= 10:
                        return 2;
                    default:
                        return 1;
                }
            }

            public static bool Small(int v) => v is >= 0 and < 10;

            public static int Count() { List<int> xs = [1, 2, 3]; return xs.Count; }

            public static int CountEmpty() { List<int> xs = []; return xs.Count; }

            public static int Length() => new int[] { 1, 2 }.Length;

            public static IEnumerable<int> Two()
            {
                yield return 1;
                yield return 2;
            }

            public static int Pick(bool b)
            {
                if (b)
                {
                    return 1;
                }

                return 2;
            }
        }
        """;

    private static int Id(CSharpMutationResult result, string mutatorId, int line) =>
        result.Mutants.Single(m => m.MutatorId == mutatorId && m.Location.StartLine == line).Id;

    [Fact]
    public void Every_mutant_compiles_into_one_assembly()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);
        Assert.Empty(result.UnresolvedErrors);
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.CompileError);
    }

    [Fact]
    public void Relational_patterns_change_in_switches_and_is_expressions()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal("other", assembly.Call(0, "Sample.G", "Sign", 0));
        Assert.Equal("positive", assembly.Call(Id(result, "pattern.gt-to-ge", 7), "Sample.G", "Sign", 0));
        Assert.Equal(2, assembly.Call(0, "Sample.G", "Bucket", 10));
        Assert.Equal(1, assembly.Call(Id(result, "pattern.ge-to-gt", 15), "Sample.G", "Bucket", 10));
        Assert.Equal(true, assembly.Call(Id(result, "pattern.lt-to-le", 24), "Sample.G", "Small", 10));
        Assert.Equal(true, assembly.Call(Id(result, "pattern.and-to-or", 24), "Sample.G", "Small", -5));
    }

    [Fact]
    public void Collections_and_arrays_are_emptied_or_filled()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(3, assembly.Call(0, "Sample.G", "Count"));
        Assert.Equal(0, assembly.Call(Id(result, "initializer.collection-expression-to-empty", 26), "Sample.G", "Count"));
        Assert.Equal(1, assembly.Call(Id(result, "initializer.empty-collection-expression-to-default", 28), "Sample.G", "CountEmpty"));
        Assert.Equal(0, assembly.Call(Id(result, "initializer.array-to-empty", 30), "Sample.G", "Length"));
    }

    [Fact]
    public void Yields_and_single_returns_can_be_removed()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        var two = (IEnumerable<int>)assembly.Call(0, "Sample.G", "Two")!;
        assembly.Activate(Id(result, "statement.remove-yield-return", 34));
        Assert.Equal([2], two);
        assembly.Activate(0);
        Assert.Equal(2, assembly.Call(Id(result, "block.remove", 41), "Sample.G", "Pick", true));
    }

    [Fact]
    public void Swaps_that_cannot_compile_are_not_proposed()
    {
        // A dictionary cannot take one element, and "or IOException" names a type, not a constant.
        CSharpMutationResult result = TestCompiler.Mutate("""
            using System;
            using System.Collections.Generic;
            using System.IO;
            public static class C
            {
                public static int M() { Dictionary<int, int> d = []; return d.Count; }
                public static bool N(Exception e) => e is ArgumentException or IOException or FormatException;
            }
            """);
        Assert.DoesNotContain(result.Mutants, m => m.MutatorId is "initializer.empty-collection-expression-to-default" or "pattern.or-to-and");
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.CompileError);
    }

    [Fact]
    public void Mutants_that_only_break_flow_together_are_rolled_back_one_by_one()
    {
        // "if (true)" skips the call that assigns v, and emptying "{ return -1; }" lets that path reach "return v":
        // each compiles on its own, so only one of the pair is dropped, not every mutant of M.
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
        string[] dropped = [.. result.Mutants.Where(m => m.Status == MutantStatus.CompileError).Select(m => m.MutatorId).Order()];
        Assert.Equal(["block.remove", "conditional.to-false"], dropped);
        Assert.Equal(MutantStatus.Pending, result.Mutants.Single(m => m.MutatorId == "conditional.to-true").Status);
    }
}

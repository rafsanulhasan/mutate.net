using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>Compiles every mutant into one assembly and checks each one behaves as its mutator says.</summary>
public sealed class SchemataTests
{
    private const string Calculator = """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace Sample;

        public static class Calc
        {
            public static int Add(int a, int b) => a + b;

            public static bool IsAdult(int age) => age >= 18;

            public static int Accumulate(int start, int step)
            {
                start += step;
                start++;
                return start;
            }

            public static string Greet(string? name) => name ?? "world";

            public static int Pick(int[] xs) => xs.First();

            public static int Nested(int a, int b, int c) => a + b * c;

            public static int CountUntilNegative(int[] xs)
            {
                int count = 0;
                foreach (int x in xs)
                {
                    if (x < 0)
                    {
                        break;
                    }

                    count++;
                }

                return count;
            }
        }
        """;

    [Fact]
    public void All_mutants_compile_into_one_assembly_without_rollback()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Calculator);
        Assert.Empty(result.UnresolvedErrors);
        Assert.Equal(0, result.RollbackRounds);
        Assert.All(result.Mutants, m => Assert.Equal(MutantStatus.Pending, m.Status));
        Assert.Equal(Enumerable.Range(1, result.Mutants.Count), result.Mutants.Select(m => m.Id));
    }

    [Fact]
    public void With_no_mutant_active_the_code_behaves_as_written()
    {
        using MutatedAssembly assembly = TestCompiler.Load(TestCompiler.Mutate(Calculator));
        Assert.Equal(5, assembly.Call(0, "Sample.Calc", "Add", 2, 3));
        Assert.Equal(true, assembly.Call(0, "Sample.Calc", "IsAdult", 18));
        Assert.Equal(13, assembly.Call(0, "Sample.Calc", "Accumulate", 10, 2));
        Assert.Equal("world", assembly.Call(0, "Sample.Calc", "Greet", [null]));
        Assert.Equal(1, assembly.Call(0, "Sample.Calc", "Pick", new[] { 1, 2, 3 }));
        Assert.Equal(14, assembly.Call(0, "Sample.Calc", "Nested", 2, 3, 4));
        Assert.Equal(2, assembly.Call(0, "Sample.Calc", "CountUntilNegative", new[] { 1, 2, -1, 3 }));
    }

    [Fact]
    public void Each_mutant_changes_behavior_only_while_active()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Calculator);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        int Id(string mutatorId, int line) => result.Mutants.Single(m => m.MutatorId == mutatorId && m.Location.StartLine == line).Id;

        Assert.Equal(-1, assembly.Call(Id("arith.plus-to-minus", 9), "Sample.Calc", "Add", 2, 3));
        Assert.Equal(false, assembly.Call(Id("rel.ge-to-gt", 11), "Sample.Calc", "IsAdult", 18));
        Assert.Equal(false, assembly.Call(Id("rel.ge-to-lt", 11), "Sample.Calc", "IsAdult", 18));
        Assert.Equal(9, assembly.Call(Id("assign.add-to-sub", 15), "Sample.Calc", "Accumulate", 10, 2));
        Assert.Equal(11, assembly.Call(Id("unary.postinc-to-postdec", 16), "Sample.Calc", "Accumulate", 10, 2));
        Assert.Equal("Bob", assembly.Call(Id("null.coalesce-left", 20), "Sample.Calc", "Greet", "Bob"));
        Assert.Equal("world", assembly.Call(Id("null.coalesce-right", 20), "Sample.Calc", "Greet", "Bob"));
        Assert.Equal(3, assembly.Call(Id("linq.first-to-last", 22), "Sample.Calc", "Pick", new[] { 1, 2, 3 }));

        // a + b * c: the outer and inner operators are separate mutants, and each leaves the other intact.
        Assert.Equal(-10, assembly.Call(Id("arith.plus-to-minus", 24), "Sample.Calc", "Nested", 2, 3, 4));
        Assert.Equal(2, assembly.Call(Id("arith.mul-to-div", 24), "Sample.Calc", "Nested", 2, 3, 4));

        Assert.Equal(3, assembly.Call(Id("statement.break-to-continue", 33), "Sample.Calc", "CountUntilNegative", new[] { 1, 2, -1, 3 }));

        // Deactivated again: original behavior.
        Assert.Equal(5, assembly.Call(0, "Sample.Calc", "Add", 2, 3));
    }

    [Fact]
    public void Coverage_capture_records_the_mutants_a_call_reaches()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Calculator);
        using MutatedAssembly assembly = TestCompiler.Load(result);

        assembly.StartCoverage();
        assembly.Call(0, "Sample.Calc", "Add", 2, 3);
        int[] hits = assembly.StopCoverage();

        int[] expected = [.. result.Mutants.Where(m => m.Location.StartLine == 9).Select(m => m.Id)];
        Assert.Equal(expected, hits);
    }

    [Fact]
    public void Mutants_that_break_definite_assignment_are_rolled_back()
    {
        // && to || leaves x unassigned on one path (CS0165 at "return x", outside the mutated site), so the
        // engine falls back to the enclosing member. Mutants in other members must not be touched.
        const string source = """
            public static class C
            {
                public static int M(int a)
                {
                    int x;
                    if (a > 0 && (x = a) > 1)
                    {
                        return x;
                    }

                    return 0;
                }

                public static int N(int a) => a + 1;
            }
            """;
        CSharpMutationResult result = TestCompiler.Mutate(source);
        Assert.Empty(result.UnresolvedErrors);
        Assert.True(result.RollbackRounds >= 1);
        Mutant andToOr = result.Mutants.Single(m => m.MutatorId == "logic.and-to-or");
        Assert.Equal(MutantStatus.CompileError, andToOr.Status);
        Assert.StartsWith("CS0165", andToOr.StatusReason, StringComparison.Ordinal);
        Mutant inN = result.Mutants.Single(m => m.Location.StartLine == 14);
        Assert.Equal(MutantStatus.Pending, inN.Status);

        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(5, assembly.Call(0, "C", "M", 5));
        Assert.Equal(1, assembly.Call(inN.Id, "C", "N", 2));
    }

    [Fact]
    public void Infinite_loop_conditions_are_left_alone_and_loops_still_compile()
    {
        const string source = """
            public static class C
            {
                public static int Loop()
                {
                    int i = 0;
                    while (true)
                    {
                        if (i > 3)
                        {
                            return i;
                        }

                        i++;
                    }
                }
            }
            """;
        CSharpMutationResult result = TestCompiler.Mutate(source);
        Assert.Empty(result.UnresolvedErrors);
        Assert.Equal(0, result.RollbackRounds);
        Assert.DoesNotContain(result.Mutants, m => m.MutatorId == "bool.true-to-false");
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(4, assembly.Call(0, "C", "Loop"));
        Assert.Equal(3, assembly.Call(result.Mutants.Single(m => m.MutatorId == "rel.gt-to-ge").Id, "C", "Loop"));
    }

    [Fact]
    public void Void_expression_bodies_keep_statement_expressions_unwrapped()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            public sealed class C
            {
                private int _n;
                public void Inc() => _n++;
                public Action Lambda() => () => _n += 2;
                public int Get() => _n + 1;
                public async Task Run() => await Task.Delay(0 + 1);
            }
            """;
        CSharpMutationResult result = TestCompiler.Mutate(source);
        Assert.Empty(result.UnresolvedErrors);
        Assert.Equal(0, result.RollbackRounds);
        Assert.DoesNotContain(result.Mutants, m => m.MutatorId is "unary.postinc-to-postdec" or "assign.add-to-sub");
        Assert.Contains(result.Mutants, m => m.MutatorId == "arith.plus-to-minus" && m.Location.StartLine == 8);
        using MutatedAssembly assembly = TestCompiler.Load(result);
    }
}

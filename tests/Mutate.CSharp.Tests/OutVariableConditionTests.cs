using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>Conditions that declare out variables get their mutants in place, without a second copy of the declaration.</summary>
public sealed class OutVariableConditionTests
{
    private const string Source = """
        using System.Collections.Generic;

        namespace Sample;

        public static class O
        {
            private static readonly Dictionary<string, int> s_map = new() { ["a"] = 1 };

            public static int Lookup(string key)
            {
                if (!s_map.TryGetValue(key, out var value))
                {
                    return -1;
                }

                return value;
            }

            public static int Parse(string text) => int.TryParse(text, out int n) && n > 2 ? n : 0;

            public static bool Either(string text) => int.TryParse(text, out int n) || n == 5;

            public static bool Same(string text) => int.TryParse(text, out _) == true;
        }
        """;

    private static int Id(CSharpMutationResult result, string mutatorId, int line) =>
        result.Mutants.Single(m => m.MutatorId == mutatorId && m.Location.StartLine == line).Id;

    [Fact]
    public void Every_mutant_compiles_into_one_assembly()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);
        Assert.Empty(result.UnresolvedErrors);
        Assert.Equal(0, result.RollbackRounds);
        string[] ids = [.. result.Mutants.Select(m => m.MutatorId)];
        Assert.Contains("logic.remove-not", ids);
        Assert.Contains("logic.and-to-or", ids);
        Assert.Contains("logic.or-to-and", ids);
        Assert.Contains("eq.eq-to-ne", ids);
    }

    [Fact]
    public void Negations_and_constant_conditions_change_the_value_in_place()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(1, assembly.Call(0, "Sample.O", "Lookup", "a"));
        Assert.Equal(-1, assembly.Call(0, "Sample.O", "Lookup", "b"));
        Assert.Equal(-1, assembly.Call(Id(result, "logic.remove-not", 11), "Sample.O", "Lookup", "a"));
        Assert.Equal(0, assembly.Call(Id(result, "logic.remove-not", 11), "Sample.O", "Lookup", "b"));
        Assert.Equal(-1, assembly.Call(Id(result, "conditional.to-true", 11), "Sample.O", "Lookup", "a"));
        Assert.Equal(0, assembly.Call(Id(result, "conditional.to-false", 11), "Sample.O", "Lookup", "b"));
        Assert.Equal(false, assembly.Call(Id(result, "eq.eq-to-ne", 23), "Sample.O", "Same", "7"));
    }

    [Fact]
    public void And_and_or_swap_without_evaluating_the_left_operand_twice()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        int andToOr = Id(result, "logic.and-to-or", 19);
        Assert.Equal(0, assembly.Call(0, "Sample.O", "Parse", "1"));
        Assert.Equal(3, assembly.Call(0, "Sample.O", "Parse", "3"));
        Assert.Equal(1, assembly.Call(andToOr, "Sample.O", "Parse", "1"));
        Assert.Equal(0, assembly.Call(andToOr, "Sample.O", "Parse", "x"));
        int orToAnd = Id(result, "logic.or-to-and", 21);
        Assert.Equal(true, assembly.Call(0, "Sample.O", "Either", "4"));
        Assert.Equal(false, assembly.Call(orToAnd, "Sample.O", "Either", "4"));
        Assert.Equal(true, assembly.Call(orToAnd, "Sample.O", "Either", "5"));
        Assert.Equal(false, assembly.Call(orToAnd, "Sample.O", "Either", "x"));
    }

    [Fact]
    public void A_swap_that_would_read_a_variable_its_call_did_not_assign_is_not_proposed()
    {
        // Either swap reads v on a path where a skipped the call that assigns it.
        CSharpMutationResult result = TestCompiler.Mutate("""
            using System.Collections.Generic;
            public static class C
            {
                public static bool M(bool a, Dictionary<int, int> d) => a || !d.TryGetValue(1, out int v) || v > 0;
            }
            """);
        Assert.DoesNotContain(result.Mutants, m => m.MutatorId == "logic.or-to-and");
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.CompileError);
    }

    [Fact]
    public void Pattern_variables_still_get_no_condition_mutants()
    {
        // "o is string s" assigns s only when it matches: "true" would read it unassigned.
        CSharpMutationResult result = TestCompiler.Mutate("""
            public static class C
            {
                public static int M(object o) => o is string s && s.Length > 3 ? s.Length : 0;
            }
            """);
        Assert.DoesNotContain(result.Mutants, m => m.MutatorId.StartsWith("conditional.", StringComparison.Ordinal) || m.MutatorId == "logic.and-to-or");
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.CompileError);
    }
}

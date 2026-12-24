using CsCheck;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>Laws of mutant placement, on generated methods that mix expressions, conditions, loops and out variables.</summary>
public sealed class PlacementPropertyTests
{
    private static readonly Gen<string> s_number = Gen.Recursive<string>((depth, number) => depth >= 3
        ? Gen.OneOf("a", "b", "n", "0", "1", "3")
        : Gen.OneOf(
            Gen.OneOf("a", "b", "n", "0", "1", "3"),
            Gen.Select(number, Gen.OneOf("+", "-", "*", "&", "|", "^"), number, (x, op, y) => $"({x} {op} {y})"),
            Gen.Select(number, Gen.OneOf("/", "%"), Gen.OneOf("1", "2", "7"), (x, op, y) => $"({x} {op} {y})"),
            Gen.Select(number, number, (x, y) => $"System.Math.Max({x}, {y})"),
            number.Select(x => $"(-{x})"),
            Gen.Select(number, number, number, (x, y, z) => $"({x} < {y} ? {z} : {x})")));

    private static readonly Gen<string> s_condition = Gen.OneOf(
        Gen.Select(s_number, Gen.OneOf("<", "<=", ">", ">=", "==", "!="), s_number, (x, op, y) => $"{x} {op} {y}"),
        Gen.Select(s_number, s_number, Gen.OneOf("&&", "||"), (x, y, op) => $"{x} > 0 {op} !({y} == 2)"),
        s_number.Select(x => $"int.TryParse(\"\" + {x}, out _) && b > 1"),
        s_number.Select(x => $"{x} is > 1 and < 9 or 0"));

    private static readonly Gen<string> s_statement = Gen.OneOf(
        Gen.Select(Gen.OneOf("=", "+=", "-=", "*=", "^="), s_number, (op, x) => $"n {op} {x};"),
        Gen.OneOf("n++;", "--n;", "log.Add(n);", ";"),
        Gen.Select(s_condition, s_number, s_number, (c, x, y) => $"if ({c}) {{ n = {x}; log.Add(n); }} else {{ n -= {y}; }}"),
        Gen.Select(s_condition, s_number, (c, x) => $"if ({c}) return {x};"),
        Gen.Select(s_number, Gen.OneOf("", "if (i == 1) continue; ", "if (n > 50) break; "), (x, jump) => $"for (int i = 0; i < 3; i++) {{ {jump}n += {x}; }}"),
        s_number.Select(x => $"{{ int local = {x}; n = local; }}"),
        s_number.Select(x => $"switch (n) {{ case 1: n = {x}; break; case > 5 when a < 3: log.Add(7); break; default: n++; break; }}"));

    private static readonly Gen<string> s_source = Gen.Select(s_statement.Array[1, 5], s_number, (body, result) => $$"""
        public static class M
        {
            public static string Run(int a, int b)
            {
                var log = new System.Collections.Generic.List<int>();
                int value = Body(a, b, log);
                return value + ":" + string.Join(",", log);
            }

            private static int Body(int a, int b, System.Collections.Generic.List<int> log)
            {
                int n = 1;
                {{string.Join("\n        ", body)}}
                return {{result}};
            }
        }
        """);

    private static readonly (int A, int B)[] s_inputs = [(0, 0), (1, 2), (3, -1), (-4, 9)];

    private static object?[] Results(MutatedAssembly assembly, int mutant) => [.. s_inputs.Select(i => assembly.Call(mutant, "M", "Run", i.A, i.B))];

    private static object?[] Results(CSharpCompilation compilation)
    {
        using var pe = new MemoryStream();
        Assert.True(compilation.Emit(pe).Success);
        pe.Position = 0;
        var context = new System.Runtime.Loader.AssemblyLoadContext("original", isCollectible: true);
        System.Reflection.MethodInfo run = context.LoadFromStream(pe).GetType("M")!.GetMethod("Run")!;
        object?[] results = [.. s_inputs.Select(i => run.Invoke(null, [i.A, i.B]))];
        context.Unload();
        return results;
    }

    [Fact]
    public void Placed_code_compiles_and_gives_the_original_result_while_no_mutant_is_active() => s_source.Sample(
        source =>
        {
            CSharpCompilation original = TestCompiler.Compile(source);
            object?[] expected = Results(original);
            foreach (Il.IlMutationMode mode in new[] { Il.IlMutationMode.Off, Il.IlMutationMode.All })
            {
                CSharpMutationResult result = TestCompiler.Mutate(original, new CSharpMutationOptions { IlMutation = mode });
                Assert.Empty(result.UnresolvedErrors);
                Assert.Empty(result.Warnings);
                using MutatedAssembly assembly = TestCompiler.Load(result);
                Assert.Equal(expected, Results(assembly, 0));
            }
        },
        iter: 4);

    [Fact]
    public void Every_mutant_lies_where_its_text_is_and_has_a_key_of_its_own_that_stays() => s_source.Sample(
        source =>
        {
            CSharpMutationResult result = MutationEngine.Mutate(TestCompiler.Compile(source), new CSharpMutationOptions(), cancellationToken: TestContext.Current.CancellationToken);
            string[] lines = source.Split('\n');
            Assert.Equal(Enumerable.Range(1, result.Mutants.Count), result.Mutants.Select(m => m.Id));
            Assert.Equal(result.Mutants.Count, result.Mutants.Select(m => m.Key).Distinct().Count());
            Assert.All(result.Mutants, m =>
            {
                Assert.Equal(m.OriginalText, source.Substring(m.Location.SpanStart, m.Location.SpanLength));
                Assert.Equal(lines.Take(m.Location.StartLine - 1).Sum(l => l.Length + 1) + m.Location.StartColumn - 1, m.Location.SpanStart);
                Assert.Equal(lines.Take(m.Location.EndLine - 1).Sum(l => l.Length + 1) + m.Location.EndColumn - 1, m.Location.SpanStart + m.Location.SpanLength);
            });

            // More space and comments, and another member before it, move the code but not its keys.
            string moved = source.Replace("private static int Body", "public static int Other(int x) => x;\n\n    private  static int Body", StringComparison.Ordinal)
                .Replace(" = ", "  = /* moved */ ", StringComparison.Ordinal);
            CSharpMutationResult again = MutationEngine.Mutate(TestCompiler.Compile(moved), new CSharpMutationOptions(), cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(result.Mutants.Select(m => m.Key), again.Mutants.Select(m => m.Key));
        },
        iter: 15);

    [Fact]
    public void A_mutant_the_filters_drop_never_changes_a_result() => s_source.Sample(
        source =>
        {
            CSharpCompilation original = TestCompiler.Compile(source);
            CSharpMutationResult filtered = MutationEngine.Mutate(original, new CSharpMutationOptions(), cancellationToken: TestContext.Current.CancellationToken);
            if (filtered.EquivalentMutants.Count == 0)
            {
                return;
            }

            HashSet<MutantKey> kept = [.. filtered.Mutants.Select(m => m.Key)];
            CSharpMutationResult all = TestCompiler.Mutate(original, new CSharpMutationOptions { Filter = new MutationFilter { KeepEquivalent = true } });
            Mutant[] dropped = [.. all.Mutants.Where(m => !kept.Contains(m.Key))];
            Assert.Equal(filtered.EquivalentMutants.Count, dropped.Length);
            using MutatedAssembly assembly = TestCompiler.Load(all);
            object?[] expected = Results(assembly, 0);
            Assert.All(dropped.Where(m => m.Status == MutantStatus.Pending), m => Assert.Equal(expected, Results(assembly, m.Id)));
        },
        iter: 4);
}

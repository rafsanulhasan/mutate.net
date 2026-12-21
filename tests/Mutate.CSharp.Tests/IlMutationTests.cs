using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MutateNet.Core;
using MutateNet.CSharp.Il;

namespace MutateNet.CSharp.Tests;

/// <summary>IL mutation: each operator on small methods, generated-code selection, schemata and the runtime switch.</summary>
public sealed class IlMutationTests
{
    private const string Operators = """
        public static class M
        {
            public static int Add(int a, int b) => a + b;
            public static int Sub(int a, int b) => a - b;
            public static int Mul(int a, int b) => a * b;
            public static int Div(int a, int b) => a / b;
            public static int Rem(int a, int b) => a % b;
            public static int And(int a, int b) => a & b;
            public static int Or(int a, int b) => a | b;
            public static int Xor(int a, int b) => a ^ b;
            public static int Shl(int a, int b) => a << b;
            public static int Shr(int a, int b) => a >> b;
            public static bool Lt(int a, int b) => a < b;
            public static bool Le(int a, int b) => a <= b;
            public static bool Gt(int a, int b) => a > b;
            public static bool Ge(int a, int b) => a >= b;
            public static bool Eq(int a, int b) => a == b;
            public static bool Ne(int a, int b) => a != b;
            public static bool NotNull(object o) => o != null;
            public static bool True() => true;
            public static bool False() => false;
            public static int Seven() => 7;
            public static long Big() => 40000000000L;
            public static double Half() => 0.5;
            public static string Text() => "abc";
            public static string Empty() => "";
            public static uint ULt(uint a, uint b) => a < b ? 1u : 2u;
            public static int BranchLt(int a, int b) { if (a < b) { return 1; } return 2; }
            public static int BranchEq(int a, int b) { if (a == b) { return 1; } return 2; }
            public static int BranchTrue(bool c) { if (c) { return 10; } return 20; }
            public static double FAdd(double a, double b) => a + b;
        }
        """;

    public static TheoryData<string, object[], string, object> OperatorCases => new()
    {
        { "Add", [7, 3], "il.arith.add-to-sub", 4 },
        { "Sub", [7, 3], "il.arith.sub-to-add", 10 },
        { "Mul", [6, 3], "il.arith.mul-to-div", 2 },
        { "Div", [6, 3], "il.arith.div-to-mul", 18 },
        { "Rem", [7, 3], "il.arith.rem-to-mul", 21 },
        { "And", [6, 3], "il.bitwise.and-to-or", 7 },
        { "Or", [6, 3], "il.bitwise.or-to-and", 2 },
        { "Xor", [6, 3], "il.bitwise.xor-to-and", 2 },
        { "Shl", [8, 1], "il.bitwise.shl-to-shr", 4 },
        { "Shr", [8, 1], "il.bitwise.shr-to-shl", 16 },
        { "Lt", [3, 3], "il.compare.lt-to-le", true },
        { "Lt", [4, 3], "il.compare.lt-to-ge", true },
        { "Le", [3, 3], "il.compare.le-to-lt", false },
        { "Le", [4, 3], "il.compare.le-to-gt", true },
        { "Gt", [3, 3], "il.compare.gt-to-ge", true },
        { "Gt", [2, 3], "il.compare.gt-to-le", true },
        { "Ge", [3, 3], "il.compare.ge-to-gt", false },
        { "Ge", [2, 3], "il.compare.ge-to-lt", true },
        { "Eq", [3, 3], "il.compare.eq-to-ne", false },
        { "Ne", [3, 3], "il.compare.ne-to-eq", true },
        { "NotNull", ["x"], "il.compare.ne-to-eq", false },
        { "True", [], "il.boolean.true-to-false", false },
        { "False", [], "il.boolean.false-to-true", true },
        { "Seven", [], "il.number.increment", 8 },
        { "Big", [], "il.number.increment", 40000000001L },
        { "Half", [], "il.number.increment", 1.5 },
        { "Text", [], "il.string.to-empty", "" },
        { "Empty", [], "il.string.empty-to-text", "mutate.net" },
        { "ULt", [3u, 3u], "il.branch.lt-to-le", 1u },
        { "BranchLt", [3, 3], "il.branch.ge-to-gt", 1 },
        { "BranchLt", [2, 3], "il.branch.ge-to-lt", 2 },
        { "BranchEq", [2, 3], "il.branch.ne-to-eq", 1 },
        { "BranchTrue", [true], "il.branch.false-to-true", 20 },
        { "FAdd", [1.5, 1.0], "il.arith.add-to-sub", 0.5 },
    };

    [Theory]
    [MemberData(nameof(OperatorCases))]
    public void Each_IL_operator_changes_the_result_only_while_its_mutant_is_active(string method, object[] args, string mutatorId, object expected)
    {
        // Release: the compiler writes branches (bge, bne.un, brfalse) rather than comparisons stored in locals.
        CSharpMutationResult result = MutateIl(Operators, OptimizationLevel.Release);
        int line = Line(Operators, $" {method}(");
        Mutant mutant = Assert.Single(result.Mutants, m => m.Location.StartLine == line && m.MutatorId == mutatorId);
        Assert.Equal("il", mutant.Origin);
        Assert.Equal("src/Sample.cs", mutant.FilePath);

        using MutatedAssembly assembly = TestCompiler.Load(result);
        object? original = assembly.Call(0, "M", method, args);
        Assert.Equal(expected, assembly.Call(mutant.Id, "M", method, args));
        Assert.NotEqual(expected, original);
        Assert.Equal(original, assembly.Call(0, "M", method, args));
    }

    [Fact]
    public void Debug_builds_get_the_same_operators_from_stored_comparisons()
    {
        CSharpMutationResult result = MutateIl(Operators, OptimizationLevel.Debug);
        using MutatedAssembly assembly = TestCompiler.Load(result);

        Mutant le = Assert.Single(result.Mutants, m => m.Location.StartLine == Line(Operators, " Le(") && m.MutatorId == "il.compare.le-to-lt");
        Assert.Equal(false, assembly.Call(le.Id, "M", "Le", 3, 3));
        // The branch on a condition a debug build stored in a local is mutated, on the condition's line.
        Mutant branch = Assert.Single(result.Mutants, m => m.Location.StartLine == Line(Operators, " BranchTrue(") && m.MutatorId.StartsWith("il.branch.", StringComparison.Ordinal));
        Assert.Equal(20, assembly.Call(branch.Id, "M", "BranchTrue", true));
        // The shift count's "& 31" is the compiler's: only the shift is mutated.
        Assert.Equal(["il.bitwise.shl-to-shr"], result.Mutants.Where(m => m.Location.StartLine == Line(Operators, " Shl(")).Select(m => m.MutatorId));
    }

    [Fact]
    public void Generated_mode_mutates_generator_output_in_IL_next_to_source_mutants()
    {
        const string user = """
            public static partial class Range
            {
                public static int Twice(int value) => value * 2;
            }
            """;
        const string generated = """
            public static partial class Range
            {
                public static bool Contains(int value)
                {
                    return value >= 0 && value <= 10;
                }
            }
            """;
        const string generatedPath = "Gen/Gen.RangeGenerator/Range.g.cs";
        CSharpCompilation compilation = TestCompiler.Compile([(user, "src/Range.cs"), (generated, generatedPath)]);

        CSharpMutationResult result = TestCompiler.Mutate(compilation, new CSharpMutationOptions
        {
            IlMutation = IlMutationMode.Generated,
            GeneratorOutput = new HashSet<string> { generatedPath },
        });

        Mutant[] source = [.. result.Mutants.Where(m => m.Origin is null)];
        Mutant[] il = [.. result.Mutants.Where(m => m.Origin == "il")];
        Assert.NotEmpty(source);
        Assert.All(source, m => Assert.Equal("src/Range.cs", m.FilePath));
        Assert.NotEmpty(il);
        Assert.All(il, m => Assert.Equal("generated/Gen/Gen.RangeGenerator/Range.g.cs", m.FilePath));
        Assert.All(il, m => Assert.Equal(5, m.Location.StartLine));
        Assert.Equal(Enumerable.Range(1, result.Mutants.Count), result.Mutants.Select(m => m.Id));
        Assert.True(il.Min(m => m.Id) > source.Max(m => m.Id));
        Assert.Equal(generated, result.SourceTexts["generated/Gen/Gen.RangeGenerator/Range.g.cs"]);
        Assert.StartsWith("return value >= 0", generated[il[0].Location.SpanStart..], StringComparison.Ordinal);

        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(result.Mutants.Count, (int)assembly.Assembly.GetType("MutateNet.Runtime.MutantControl")!.GetProperty("MutantCount")!.GetValue(null)!);
        Mutant upper = Assert.Single(il, m => m.MutatorId == "il.branch.gt-to-ge" || m.MutatorId == "il.compare.le-to-lt");
        Assert.Equal(true, assembly.Call(0, "Range", "Contains", 10));
        Assert.Equal(false, assembly.Call(upper.Id, "Range", "Contains", 10));
        Mutant twice = Assert.Single(source, m => m.ReplacementText.Contains('/', StringComparison.Ordinal));
        Assert.Equal(5, assembly.Call(twice.Id, "Range", "Twice", 10));

        // The IL switch records coverage like the source one.
        assembly.StartCoverage();
        assembly.Call(0, "Range", "Contains", 5);
        int[] covered = assembly.StopCoverage();
        Assert.Contains(upper.Id, covered);
        Assert.DoesNotContain(twice.Id, covered);
    }

    [Fact]
    public async Task Generated_mode_leaves_hand_written_code_and_compiler_plumbing_alone()
    {
        const string generated = """
            using System.Threading.Tasks;
            public static class Gen
            {
                public static async Task<int> AddAsync(int a, int b)
                {
                    await Task.Yield();
                    return a + b;
                }

                public static System.Func<int, int> Adder(int a) => b => a + b;
            }
            """;
        CSharpCompilation compilation = TestCompiler.Compile([("public static class User { public static int One() => 1; }", "src/User.cs"), (generated, "obj/Gen.g.cs")]);

        CSharpMutationResult result = TestCompiler.Mutate(compilation, new CSharpMutationOptions { IlMutation = IlMutationMode.Generated, GeneratorOutput = new HashSet<string>() });

        Mutant[] il = [.. result.Mutants.Where(m => m.Origin == "il")];
        Assert.DoesNotContain(il, m => m.FilePath == "src/User.cs");
        // a + b in the state machine and in the lambda, and nothing else: no state numbers, no builder calls.
        Assert.Equal(["il.arith.add-to-sub", "il.arith.add-to-sub"], il.Select(m => m.MutatorId));
        Assert.Equal([7, 10], il.Select(m => m.Location.StartLine));

        using MutatedAssembly assembly = TestCompiler.Load(result);
        MethodInfo addAsync = assembly.Assembly.GetType("Gen")!.GetMethod("AddAsync")!;
        assembly.Activate(il[0].Id);
        Assert.Equal(1, await (Task<int>)addAsync.Invoke(null, [3, 2])!);
        assembly.Activate(0);
        Assert.Equal(5, await (Task<int>)addAsync.Invoke(null, [3, 2])!);
        var adder = (Func<int, int>)assembly.Call(0, "Gen", "Adder", 3)!;
        assembly.Activate(il[1].Id);
        Assert.Equal(1, adder(2));
        assembly.Activate(0);
        Assert.Equal(5, adder(2));
    }

    [Fact]
    public void Excluded_IL_mutators_are_not_placed()
    {
        CSharpMutationResult all = MutateIl(Operators, OptimizationLevel.Release, new MutationFilter { ExcludeMutators = ["il.*"] });
        Assert.Empty(all.Mutants);

        CSharpMutationResult noArithmetic = MutateIl(Operators, OptimizationLevel.Release, new MutationFilter { ExcludeMutators = ["il.arith.*"] });
        Assert.DoesNotContain(noArithmetic.Mutants, m => m.MutatorId.StartsWith("il.arith.", StringComparison.Ordinal));
        Assert.Contains(noArithmetic.Mutants, m => m.MutatorId.StartsWith("il.bitwise.", StringComparison.Ordinal));
    }

    [Fact]
    public void All_mode_replaces_source_mutation_and_keys_are_stable()
    {
        CSharpMutationResult first = MutateIl(Operators, OptimizationLevel.Release);
        CSharpMutationResult second = MutateIl(Operators, OptimizationLevel.Release);

        Assert.All(first.Mutants, m => Assert.Equal("il", m.Origin));
        Assert.Equal(first.Mutants.Select(m => m.Key), second.Mutants.Select(m => m.Key));
        Assert.Equal(first.Mutants.Count, first.Mutants.Select(m => m.Key).Distinct().Count());
    }

    [Theory]
    [InlineData(OptimizationLevel.Debug)]
    [InlineData(OptimizationLevel.Release)]
    public void Every_IL_mutant_of_varied_code_is_valid_IL(OptimizationLevel optimization)
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading.Tasks;

            public struct Point { public int X; public int Y; public readonly int Sum => X + Y; }

            public static class Varied
            {
                public static string Run(int n)
                {
                    var parts = new List<string>();
                    for (int i = 0; i < n; i++)
                    {
                        try
                        {
                            if (i % 3 == 0) { parts.Add("fizz"); continue; }
                            parts.Add(Classify(i, i * 2.5, (uint)i, i > 2 ? null : "x"));
                        }
                        catch (DivideByZeroException) when (i != 0)
                        {
                            parts.Add("div");
                        }
                        finally
                        {
                            n -= i > 100 ? 1 : 0;
                        }
                    }

                    var p = new Point { X = n, Y = parts.Count };
                    parts.Add(p.Sum.ToString());
                    parts.Add(Generic(n, n + 1).ToString());
                    parts.Add(string.Join(",", Enumerable.Range(0, n).Where(x => x % 2 == 1).Select(x => x << 1)));
                    parts.Add(Async(n).GetAwaiter().GetResult().ToString());
                    switch (n % 4) { case 0: parts.Add("zero"); break; case 1: parts.Add("one"); break; default: parts.Add("many"); break; }
                    return string.Concat(parts);
                }

                private static string Classify(int i, double d, uint u, string? s)
                {
                    bool big = d >= 5.0 || u > 3u;
                    long l = i * 1000L;
                    return (big ? "B" : "s") + (s ?? "null") + (s is null ? 1 : 0) + (l != 0 ? (100 / i) : -1) + (d < 1.5f ? 'c' : 'd');
                }

                private static T Generic<T>(T a, T b) where T : IComparable<T> => a.CompareTo(b) <= 0 ? b : a;

                private static async Task<int> Async(int n)
                {
                    int total = 0;
                    for (int i = 0; i < n; i++) { await Task.Yield(); total += i ^ 1; }
                    return total;
                }
            }
            """;
        CSharpMutationResult result = MutateIl(source, optimization);
        Assert.True(result.Mutants.Count > 50, $"{result.Mutants.Count} mutants");
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(Compile(source, optimization), assembly.Call(0, "Varied", "Run", 7));

        // The page is sized by MutantCount, which the rewrite raised to count the IL mutants; its hit limit stops
        // the mutants that loop forever.
        string directory = Directory.CreateTempSubdirectory("mutate-il-").FullName;
        using (var page = Mtp.ControlPage.Create(Path.Combine(directory, "host.ctl"), result.Mutants.Count))
        {
            Assert.True(assembly.AttachControlFile(page.Path));
            MethodInfo run = assembly.Assembly.GetType("Varied")!.GetMethod("Run")!;
            foreach (Mutant mutant in result.Mutants)
            {
                page.Activate(mutant.Id, hitLimit: 100_000);
                try
                {
                    run.Invoke(null, [7]);
                }
                catch (TargetInvocationException exception) when (exception.InnerException is not (InvalidProgramException or BadImageFormatException or AccessViolationException))
                {
                    // A mutant may throw (that kills it); it must not make invalid code.
                }
            }

            page.Activate(0, hitLimit: 0);
        }

        Directory.Delete(directory, recursive: true);
    }

    private static string? Compile(string source, OptimizationLevel optimization)
    {
        CSharpCompilation compilation = TestCompiler.Compile(source);
        compilation = compilation.WithOptions(compilation.Options.WithOptimizationLevel(optimization));
        using var pe = new MemoryStream();
        Assert.True(compilation.Emit(pe).Success);
        var context = new System.Runtime.Loader.AssemblyLoadContext("plain", isCollectible: true);
        try
        {
            pe.Position = 0;
            return (string?)context.LoadFromStream(pe).GetType("Varied")!.GetMethod("Run")!.Invoke(null, [7]);
        }
        finally
        {
            context.Unload();
        }
    }

    private static CSharpMutationResult MutateIl(string source, OptimizationLevel optimization, MutationFilter? filter = null)
    {
        CSharpCompilation compilation = TestCompiler.Compile(source);
        compilation = compilation.WithOptions(compilation.Options.WithOptimizationLevel(optimization));
        return TestCompiler.Mutate(compilation, new CSharpMutationOptions { IlMutation = IlMutationMode.All, Filter = filter ?? MutationFilter.All, GeneratorOutput = new HashSet<string>() });
    }

    private static int Line(string source, string text) =>
        source.Split('\n').Select((line, index) => (line, index)).First(l => l.line.Contains(text, StringComparison.Ordinal)).index + 1;
}

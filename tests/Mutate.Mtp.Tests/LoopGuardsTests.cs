using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
using MutateNet.Core;
using MutateNet.CSharp;

namespace MutateNet.Mtp.Tests;

/// <summary>The guards in loops and in methods that call themselves: where they go, and that the code still does the same.</summary>
public sealed class LoopGuardsTests : IDisposable
{
    private const string Source =
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;

        public interface INode { int Depth(); }
        public sealed class Leaf : INode { public int Depth() => 1; }
        public sealed class Branch(INode child) : INode { int INode.Depth() => 1 + child.Depth(); }

        public static class Code
        {
            public static int For(int n) { int sum = 0; for (int i = 0; i < n; i++) { sum += i; } return sum; }
            public static int Forever(int n) { for (;;) { if (--n < 0) { return n; } } }
            public static int Do(int n) { do { n--; } while (n > 0); return n; }
            public static int Each(int n) { int sum = 0; foreach (int i in Enumerable.Range(0, n)) { sum += i; } return sum; }
            public static int Nested(int n) { int sum = 0; for (int i = 0; i < n; i++) { for (int j = 0; j < i; j++) { sum++; } } return sum; }
            public static int Goto(int n) { again: if (n > 3) { n -= 2; goto again; } return n; }

            public static int Try(int n)
            {
                int caught = 0;
                while (n > 0)
                {
                    try { n--; if (n % 2 == 0) { continue; } throw new InvalidOperationException(); }
                    catch (InvalidOperationException) { caught++; }
                    finally { caught += 10; }
                }

                return caught;
            }

            public static int Switch(int n)
            {
                int sum = 0;
                while (true)
                {
                    switch (n--) { case 0: return sum; case 1: sum += 5; break; case 2: sum += 7; break; case 3: continue; default: sum++; break; }
                }
            }

            public static int Fact(int n) => n == 0 ? 1 : n * Fact(n - 1);
            public static int Even(int n) => n == 0 ? 1 : Odd(n - 1);
            public static int Odd(int n) => n == 0 ? 0 : Even(n - 1);
            public static int Tree(int n) { INode node = new Leaf(); for (int i = 0; i < n; i++) { node = new Branch(node); } return node.Depth(); }
            public static int Lambda(int n) => n == 0 ? 0 : Enumerable.Range(0, 1).Sum(_ => 1 + Lambda(n - 1));
            public static int Async(int n) => CountAsync(n).Result;
            private static async Task<int> CountAsync(int n) { int sum = 0; while (n-- > 0) { await Task.Yield(); sum += 2; } return sum == 0 ? 0 : sum + await CountAsync(n); }
            public static int Iterator(int n) => Down(n).Sum();
            private static IEnumerable<int> Down(int n) { while (n > 0) { yield return n--; } }
            public static int Plain(int n) => n + 1;
        }
        """;

    private readonly string _root = Directory.CreateTempSubdirectory("mutate-guards-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Mutated(OptimizationLevel level, string source = Source)
    {
        MetadataReference[] references = [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal)).Select(p => MetadataReference.CreateFromFile(p))];
        var compilation = CSharpCompilation.Create("Code", [CSharpSyntaxTree.ParseText(source, path: "Code.cs", encoding: System.Text.Encoding.UTF8, cancellationToken: TestContext.Current.CancellationToken)], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level));
        CSharpMutationResult result = MutationEngine.Mutate(compilation, new CSharpMutationOptions(), cancellationToken: TestContext.Current.CancellationToken);
        string path = Path.Combine(_root, $"{level}.dll");
        using (FileStream file = File.Create(path))
        {
            MutationEngine.Emit(result, file, null, TestContext.Current.CancellationToken).Success.ShouldBeTrue();
        }

        return path;
    }

    private static Dictionary<string, object?> Results(string path)
    {
        var context = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            return context.LoadFromStream(stream).GetType("Code")!.GetMethods(BindingFlags.Public | BindingFlags.Static).ToDictionary(m => m.Name, m => m.Invoke(null, [6]));
        }
        finally
        {
            context.Unload();
        }
    }

    [Theory]
    [InlineData(OptimizationLevel.Debug)]
    [InlineData(OptimizationLevel.Release)]
    public void Code_with_guards_does_the_same(OptimizationLevel level)
    {
        string mutated = Mutated(level), copy = Path.Combine(_root, "copy.dll");
        var guards = new LoopGuards(1000);

        guards.Add(mutated, copy);

        Dictionary<string, string[]> calls = Calls(copy);
        Assert.Multiple(
            () => Results(copy).ShouldBe(Results(mutated)),
            () => calls.Keys.Order().ShouldBe(["CountAsync", "Do", "Down", "Each", "Even", "Fact", "For", "Forever", "Goto", "INode.Depth", "Lambda", "Nested", "Odd", "Switch", "Tree", "Try"], ignoreOrder: true),
            () => calls["For"].ShouldBe(["Loop"]),
            () => calls["Nested"].ShouldBe(["Loop", "Loop"]),
            () => calls["Fact"].ShouldBe(["Enter"]),
            () => calls["CountAsync"].ShouldContain("Loop"),
            () => calls["CountAsync"].ShouldContain("Enter"),
            () => Numbers(copy).ShouldBe(Enumerable.Range(1001, guards.Slots - 1000), ignoreOrder: true));
    }

    /// <summary>The guards in each method; those of a state machine or lambda under the method it was written in.</summary>
    private static Dictionary<string, string[]> Calls(string path)
    {
        using ModuleDefinition module = ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(path)));
        return module.GetTypes().Where(t => !t.FullName.StartsWith("MutateNet.", StringComparison.Ordinal)).SelectMany(t => t.Methods).Where(m => m.HasBody)
            .Select(m => (Name: Written(m), Guards: m.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().Where(r => r.DeclaringType.Name == "MutantControl" && r.Name is "Loop" or "Enter").Select(r => r.Name)))
            .Where(m => m.Guards.Any())
            .GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.SelectMany(m => m.Guards).ToArray());

        static string Written(MethodDefinition method)
        {
            string name = method.Name.StartsWith('<') ? method.Name : method.DeclaringType.Name.StartsWith('<') ? method.DeclaringType.Name : method.Name;
            return name.StartsWith('<') ? name[1..name.IndexOf('>', StringComparison.Ordinal)] : name;
        }
    }

    private static int[] Numbers(string path)
    {
        using ModuleDefinition module = ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(path)));
        return [.. module.GetTypes().Where(t => !t.FullName.StartsWith("MutateNet.", StringComparison.Ordinal)).SelectMany(t => t.Methods).Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Where(i => i.Operand is MethodReference { Name: "Loop" or "Enter", DeclaringType.Name: "MutantControl" }).Select(i => (int)i.Previous.Operand)];
    }

    [Fact]
    public void An_assembly_that_two_test_projects_load_gets_its_guards_once()
    {
        string mutated = Mutated(OptimizationLevel.Release), first = Path.Combine(_root, "1.dll"), second = Path.Combine(_root, "2.dll");
        var guards = new LoopGuards(7);

        guards.Add(mutated, first);
        int slots = guards.Slots;
        guards.Add(mutated, second);

        Assert.Multiple(
            () => slots.ShouldBeGreaterThan(7),
            () => guards.Slots.ShouldBe(slots),
            () => File.ReadAllBytes(second).ShouldBe(File.ReadAllBytes(first)));
    }

    [Theory]
    [InlineData(OptimizationLevel.Debug, true)]
    [InlineData(OptimizationLevel.Release, false)]
    public void A_debug_build_gets_its_guards_and_is_optimized_when_asked(OptimizationLevel level, bool debug)
    {
        string mutated = Mutated(level), asBuilt = Path.Combine(_root, "1.dll"), optimized = Path.Combine(_root, "2.dll");
        var guards = new LoopGuards(1000);

        guards.Add(mutated, asBuilt);
        guards.Add(mutated, optimized, optimize: true);

        Assert.Multiple(
            () => SandboxAssembly.IsNotOptimized(asBuilt).ShouldBe(debug),
            () => SandboxAssembly.IsNotOptimized(optimized).ShouldBeFalse(),
            () => Calls(optimized).Keys.ShouldBe(Calls(asBuilt).Keys, ignoreOrder: true),
            () => Results(optimized).ShouldBe(Results(mutated)));
    }

    [Fact]
    public void A_debug_build_without_loops_is_optimized_all_the_same()
    {
        string plain = Mutated(OptimizationLevel.Debug, "public static class Code { public static int Add(int a) => a + 1; }"), copy = Path.Combine(_root, "copy.dll");
        var guards = new LoopGuards(7);

        guards.Add(plain, copy, optimize: true);

        Assert.Multiple(
            () => SandboxAssembly.IsNotOptimized(copy).ShouldBeFalse(),
            () => Results(copy).ShouldBe(Results(plain)),
            () => guards.Slots.ShouldBe(7));
    }

    [Fact]
    public void An_assembly_that_cannot_or_need_not_be_rewritten_stays()
    {
        string broken = Path.Combine(_root, "broken.dll"), copy = Path.Combine(_root, "copy.dll");
        File.WriteAllText(broken, "no assembly");
        File.WriteAllText(copy, "as it was");
        string plain = Mutated(OptimizationLevel.Release, "public static class Code { public static int Add(int a, int b) => a + b; }");
        var guards = new LoopGuards(7);

        Should.NotThrow(() =>
        {
            guards.Add(broken, copy);
            guards.Add(typeof(LoopGuardsTests).Assembly.Location, copy); // not mutated
            guards.Add(plain, copy);
        });

        Assert.Multiple(
            () => File.ReadAllText(copy).ShouldBe("as it was"),
            () => guards.Slots.ShouldBe(7));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("1;2;", "")]
    [InlineData("0;", "0")]
    [InlineData("1;0;1", "0 1")]
    [InlineData("1;2;0;4;3;0", "0 1 2 3 4")]
    [InlineData("1,2;;3;1,4;", "")]
    [InlineData("2;0;3;2", "2 3")]
    [InlineData("1,1;2;3,0;4;", "0 1 2")]
    public void The_methods_on_a_cycle_are_those_that_can_come_back_to_themselves(string calls, string expected)
    {
        int[][] graph = calls.Length == 0 ? [] : [.. calls.Split(';').Select(c => c.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray())];

        string.Join(' ', MethodCycles.OnCycles(graph).Order()).ShouldBe(expected);
    }
}

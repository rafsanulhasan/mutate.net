using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
using MutateNet.CSharp.Architecture;

namespace MutateNet.CSharp.Tests;

/// <summary>Which tests count as architecture tests: those that run code that uses a rule library, and no others.</summary>
public sealed class ArchitectureTestFinderTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("mutate-arch-find-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Emit(string assembly, string source, params string[] references)
    {
        // Optimized: a debug build keeps more in variables, and has async state machines that are classes.
        CSharpCompilation compilation = TestCompiler.Compile("class Empty;", optimization: OptimizationLevel.Release).RemoveAllSyntaxTrees().WithAssemblyName(assembly)
            .AddReferences(references.Select(r => MetadataReference.CreateFromFile(r)))
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken));
        string path = Path.Combine(_directory, assembly + ".dll");
        var emit = compilation.Emit(path, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        return path;
    }

    private string EmitLibrary(string assembly = "NetArchTest.Rules") => Emit(assembly, """
        namespace Lib
        {
            public class Rule { }
            public class Rule<T> { }
            public static class Rules { public static void Check() { } public static int Count; }
        }
        """);

    /// <summary>The methods of the test assembly that are architecture tests, as Type.Method.</summary>
    private string Found(string source, string library = "NetArchTest.Rules")
    {
        string tests = Emit("Tests", "using System.Collections.Generic; using Lib;\n" + source, EmitLibrary(library));
        ArchitectureTests found = ArchitectureTests.Find(tests);
        using ModuleDefinition module = ModuleDefinition.ReadModule(tests);
        return string.Join(' ', module.GetTypes().Where(t => !t.Name.Contains('<')).SelectMany(t => Methods(t).Select(m => $"{t.Name}.{m}")).Distinct()
            .Where(found.Contains).Order(StringComparer.Ordinal));

        static IEnumerable<string> Methods(TypeDefinition type) =>
            type.Methods.Where(m => !m.IsConstructor).Select(m => m.Name).Concat(type.BaseType is TypeDefinition parent ? Methods(parent) : []);
    }

    [Theory]
    // What a method itself uses: a call, a field, a type, a local, a parameter.
    [InlineData("class T { void Call() { Rules.Check(); } void Not() { } }", "T.Call")]
    [InlineData("class T { int Field() { return Rules.Count; } int Not() { return 1; } }", "T.Field")]
    [InlineData("class T { bool Load(object o) { return o is Rule; } bool Not(object o) { return o is string; } }", "T.Load")]
    [InlineData("class T { void Local() { List<Rule[]> r = null; Take(ref r); } void Not() { List<int[]> r = null; Take(ref r); } static void Take<A>(ref A a) { } }", "T.Local")]
    [InlineData("class T { void Pair(Dictionary<Rule, Rule> r) { } void Not(Dictionary<int, int> r) { } }", "T.Pair")]
    [InlineData("class T { void Generic(Rule<int> r) { } void Method<A>(A r) { } }", "T.Generic")]
    [InlineData("class T { void Result() { Own.Make(); } void Not() { Own.Other(); } } class Own { public static Rule Make() => null; public static int Other() { return 1; } }", "T.Result")]
    [InlineData("class T { object Read() => Own.Kept; void Not() { var x = Own.Other; } } class Own { public static Rule Kept; public static int Other; }", "T.Read")]
    // Through other methods, however far away, but not through one that only has the same name or the same number of parameters.
    [InlineData("class T { void One() { Two(); } void Two() { Three(); } void Three() { Rules.Check(); } void Four() { Three(); } void Not() { } }", "T.Four T.One T.Three T.Two")]
    [InlineData("class T { void One() { H.Do(1); } void Two() { H.Do(); } void Three() { H.Be(); } } class H { public static void Do() { Rules.Check(); } public static void Do(int a) { } public static void Be() { } }", "H.Do T.Two")]
    [InlineData("class T { void Loop(int n) { Loop(n - 1); Rules.Check(); } void Not(int n) { Not(n - 1); } }", "T.Loop")]
    [InlineData("class T { void Uses() { G<int>.Do(); } void Not() { G<int>.Be(); } } class G<A> { public static void Do() { Rules.Check(); } public static void Be() { } }", "G`1.Do T.Uses")]
    [InlineData("abstract class T { public abstract void Shape(); void Uses() { Rules.Check(); } }", "T.Uses")]
    // Constructors: every test of the class runs one, a caller only the one it calls.
    [InlineData("class T { T() { Rules.Check(); } void A() { } void B() { } } class Other { void C() { } }", "T.A T.B")]
    [InlineData("class Base { public void Kept() { } } class T : Base { T() { Rules.Check(); } void Own() { } }", "T.Kept T.Own")]
    [InlineData("class Base { public Base() { Rules.Check(); } } class T : Base { void A() { } }", "T.A")]
    [InlineData("class T { void One() { new H(); } void Two() { new H(1); } } class H { public H() { Rules.Check(); } public H(int a) { } }", "T.One")]
    [InlineData("class T { void One(H h) { h.Do(); } void Two(H h) { } void Three(object o) { var h = o as H; if (h != null) System.Console.Write(h); System.Console.Write(h); } void Four() { var t = typeof(H); } void Five() { Get(); } static H Get() { return null; } void Six() { var h = s_h; } static H s_h; } class H { public H() { Rules.Check(); } public void Do() { } }", "H.Do T.One")]
    [InlineData("class T { T(H h) { } void A() { } } class H { H() { Rules.Check(); } }", "T.A")]
    [InlineData("class T { T(H h) { } void A() { } } class H { void Do() { Rules.Check(); } }", "H.Do")]
    [InlineData("class T { void A() { new H(null); } } class H { public H(H other) { } H() { Rules.Check(); } }", "")]
    // A static constructor runs for who uses its class.
    [InlineData("class T { void One() { H.Do(); } void Two() { var x = H.Kept; } void Three() { } } class H { static H() { Rules.Check(); } public static void Do() { } public static int Kept; }", "T.One T.Two")]
    [InlineData("class T { void One() { H.Do(); } void Two(H h) { var x = h.Kept; } void Three() { new H(); } } class H { static void Not() { Rules.Check(); } public static void Do() { } public int Kept; }", "H.Not")]
    [InlineData("class T { void One(H h) { var x = h.Kept; } } class H { H() { Rules.Check(); } public int Kept; }", "")]
    // The closure and the iterator the compiler makes.
    [InlineData("class T { void Lambda() { int n = 1; System.Action a = () => { n++; Rules.Check(); }; } void Not() { int n = 1; System.Action a = () => n++; } }", "T.Lambda")]
    [InlineData("class T { IEnumerable<int> Many() { yield return 1; Rules.Check(); } IEnumerable<int> Not() { yield return 1; } }", "T.Many")]
    [InlineData("class T { async System.Threading.Tasks.Task Later() { await System.Threading.Tasks.Task.Yield(); Rules.Check(); } async System.Threading.Tasks.Task Not() { await System.Threading.Tasks.Task.Yield(); } }", "T.Later")]
    public void Only_methods_that_run_library_code_are_found(string source, string expected) => Assert.Equal(expected, Found(source));

    [Theory]
    [InlineData("NetArchTest.Rules", "T.A")]
    [InlineData("ArchUnitNET", "T.A")]
    [InlineData("ArchUnitNET.xUnitV3", "T.A")]
    [InlineData("My.NetArchTest", "")]
    [InlineData("My.ArchUnitNET", "")]
    public void The_library_is_known_by_the_start_of_its_name(string library, string expected) =>
        Assert.Equal(expected, Found("class T { void A() { Rules.Check(); } }", library));

    [Fact]
    public void Arguments_do_not_count_and_a_name_can_have_a_parenthesis()
    {
        string path = Emit("Tests", "namespace N { class T { class In { void A() { Lib.Rules.Check(); } void B() { Lib.Rules.Check(); } void Not() { } } } }", EmitLibrary());
        using (var module = ModuleDefinition.ReadModule(path, new ReaderParameters { InMemory = true }))
        {
            // As F# writes a test named with double backticks.
            module.GetType("N.T/In").Methods.Single(m => m.Name == "B").Name = "one (or two) rules";
            module.Write(path);
        }

        ArchitectureTests found = ArchitectureTests.Find(path);

        Assert.False(found.IsEmpty);
        Assert.All(
            ["N.T+In.A", "N.T/In.A", "N.T.In.A", "N.T+In.A(x: \"a(b\")", "N.T+In.one (or two) rules", "N.T+In.one (or two) rules(x: (1))"],
            name => Assert.True(found.Contains(name), name));
        Assert.All(["N.T+In.Not", "N.T+In.Not(N.T+In.A)", "N.T+In.one ", "N.T+In.", "", "(", "N.T+In.A2"], name => Assert.False(found.Contains(name), name));
        Assert.Throws<ArgumentNullException>("fullyQualifiedName", () => found.Contains(null!));
    }

    [Fact]
    public void What_cannot_be_read_has_no_architecture_tests()
    {
        string text = Path.Combine(_directory, "text.dll");
        File.WriteAllText(text, "no assembly");

        Assert.Same(ArchitectureTests.None, ArchitectureTests.Find(text));
        Assert.Same(ArchitectureTests.None, ArchitectureTests.Find(Path.Combine(_directory, "missing.dll")));
        Assert.Same(ArchitectureTests.None, ArchitectureTests.Find(Emit("Plain", "class T { void A() { } }")));
        Assert.True(ArchitectureTests.None.IsEmpty);
        Assert.False(ArchitectureTests.None.Contains("T.A"));
    }
}

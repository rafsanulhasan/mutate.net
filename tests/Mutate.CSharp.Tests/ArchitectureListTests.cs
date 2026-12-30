using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MutateNet.Core;
using MutateNet.CSharp.Architecture;
using MutateNet.CSharp.Mutators;

namespace MutateNet.CSharp.Tests;

/// <summary>Every architecture mutant, with its line, of assemblies that hold the cases the arch.* mutators handle and the near misses they leave alone.</summary>
public sealed class ArchitectureListTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("mutate-arch-list-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private CSharpCompilation Compile(string assembly, string source, params string[] references)
    {
        CSharpCompilation compilation = TestCompiler.Compile("class Empty;").RemoveAllSyntaxTrees().WithAssemblyName(assembly)
            .AddReferences(references.Select(r => MetadataReference.CreateFromFile(Path.Combine(_directory, r + ".dll"))))
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview), assembly + ".cs", System.Text.Encoding.UTF8, TestContext.Current.CancellationToken));
        var emit = compilation.Emit(Path.Combine(_directory, assembly + ".dll"), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        return compilation;
    }

    private void Check(CSharpCompilation compilation, string[] tests, string expected, params string[] exclude)
    {
        var filter = new MutationFilter { Profile = MutatorProfile.Strong, ExcludeMutators = exclude };
        string assembly = Path.Combine(_directory, compilation.AssemblyName + ".dll");
        (List<Mutant> mutants, IAssemblyVariants? variants) = ArchitectureEngine.Generate(
            compilation,
            assembly,
            [.. tests.Select(t => Path.Combine(_directory, t + ".dll"))],
            new FileFilter(null, filter),
            MutatorSelection.For(filter),
            TestCompiler.Comments(compilation),
            1,
            TestContext.Current.CancellationToken);

        Assert.Equal(expected.ReplaceLineEndings("\n"), string.Join('\n', mutants.Select(m => $"{m.Location.StartLine} {m.MutatorId}: {m.ReplacementText}; {m.Description}")));
        SourceText(compilation, mutants);
        Assert.Equal(Enumerable.Range(1, mutants.Count), variants!.MutantIds.Order());

        // Each copy is a changed assembly that still loads.
        string original = Describe(File.ReadAllBytes(assembly));
        foreach (Mutant mutant in mutants)
        {
            Assert.NotEqual(original, Describe(variants.Create(mutant.Id, assembly).Assembly));
        }
    }

    private static void SourceText(CSharpCompilation compilation, List<Mutant> mutants)
    {
        string text = compilation.SyntaxTrees[0].ToString();
        Assert.All(mutants, m => Assert.Equal(text.Substring(m.Location.SpanStart, m.Location.SpanLength), m.OriginalText));
        Assert.All(mutants, m => Assert.Equal(text.Split('\n')[m.Location.StartLine - 1][(m.Location.StartColumn - 1)..(m.Location.EndColumn - 1)], m.OriginalText));
    }

    /// <summary>The types of an assembly, their attributes, their fields' and the types their methods use.</summary>
    private static string Describe(byte[] assembly)
    {
        using var module = Mono.Cecil.ModuleDefinition.ReadModule(new MemoryStream(assembly));
        return string.Join('\n', module.GetTypes().Select(t =>
            $"{t.FullName} {t.Attributes} {string.Join(',', t.CustomAttributes.Select(a => a.AttributeType.Name))} {string.Join(',', t.Fields.Select(f => f.Name + f.Attributes))} "
            + string.Join(',', t.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions).Select(i => (i.Operand as Mono.Cecil.TypeReference)?.FullName))));
    }

    /// <summary>The .deps.json of a test application, naming what is a project and what a package.</summary>
    private void WriteDependencies(string tests, string[] projects, string[] packages)
    {
        var libraries = new Dictionary<string, object> { ["Bare/1.0.0"] = new { type = "project" } };
        // A project without an assembly of its own has no "runtime".
        var target = new Dictionary<string, object> { ["Bare/1.0.0"] = new { dependencies = new { } } };
        foreach ((string name, string type) in projects.Select(p => (p, "project")).Concat(packages.Select(p => (p, "package"))))
        {
            libraries[name + "/1.0.0"] = new { type };
            target[name + "/1.0.0"] = new { runtime = new Dictionary<string, object> { [$"lib/net/{name}.dll"] = new { } } };
        }

        File.WriteAllText(
            Path.Combine(_directory, tests + ".deps.json"),
            JsonSerializer.Serialize(new { targets = new Dictionary<string, object> { ["net"] = target }, libraries }));
    }

    [Fact]
    public void Shapes_and_attributes()
    {
        CSharpCompilation compilation = Compile("Shapes", """
            using System;
            using System.Runtime.InteropServices;
            namespace App.Models
            {
                public sealed class MarkAttribute : Attribute;
                [Mark] public sealed class Money { private readonly int _cents = 1; public int Cents() => _cents; }
                [Mark, Obsolete] public sealed partial class Account { public int Total { get; } = 1; }
                partial class Account { }
                [Mark] internal static class Tools { public static int One() => 1; }
                internal abstract class Shape { private readonly int _a, _b; private int _c; }
                class Plain { static int s_n; readonly int _n; }
                internal struct Pair { public readonly int A; }
                internal enum Kind { One }
                internal delegate void Changed();
                internal sealed class Captured(int total) { public int Total() => total; }
                [Obsolete] public sealed record Row(int A);
                public sealed class Empty { static int s_x; }
                class Program { static void Main() { } }
                // mutate-disable-next-line arch.unseal
                public sealed class Off { }
                public interface IShape { }
            }
            public sealed class Global { }
            """);

        Check(compilation, [], """
            7 arch.make-mutable: public sealed partial class Account /* Total is not readonly */; App.Models.Account has a field that is not readonly (Total) (stands for 5 similar types)
            7 arch.remove-attribute: /* without [Mark] */ public sealed partial class Account; App.Models.Account has lost its [Mark] attribute (stands for 3 similar types)
            7 arch.unseal: public partial class Account; App.Models.Account is no longer sealed (stands for 7 similar types)
            15 arch.make-public: public sealed class Captured; App.Models.Captured is public instead of internal (stands for 7 similar types)
            21 arch.drop-interface-prefix: public interface ShapeMutant; App.Models.IShape is named ShapeMutant, without the prefix I
            23 arch.unseal: public class Global; Global is no longer sealed
            """);
    }

    /// <summary>The copies are made without symbols here: this test's assemblies have no .pdb.</summary>
    [Fact]
    public void A_property_of_a_generic_interface_keeps_its_whole_name()
    {
        CSharpCompilation compilation = Compile("Explicit", """
            namespace App
            {
                public interface IBox<T> { T Item { get; } }
                public class Box : IBox<int> { int IBox<int>.Item { get; } = 1; }
            }
            """);
        Check(compilation, [], """
            3 arch.drop-interface-prefix: public interface Box; App.IBox`1 is named Box, without the prefix I
            4 arch.make-mutable: public class Box /* App.IBox<System.Int32>.Item is not readonly */; App.Box has a field that is not readonly (App.IBox<System.Int32>.Item)
            """);
    }

    [Fact]
    public void Names_and_namespaces()
    {
        CSharpCompilation compilation = Compile("Names", """
            namespace App
            {
                public class Billing { }
                public class PayHandler { }
            }
            namespace App.Orders
            {
                public interface IOrders { }
                public interface IOrders<T> { }
                public interface Inner { }
                public interface I { }
                public interface IUsed { }
                public class PlaceHandler { }
                public class CancelHandler<T> { }
                public class Cancel<T> { }
                public class PayHandler { }
                public class Orders { }
                public class OrderStore { }
                public class HTTPHandler { }
                public class Handler { }
                public class ShipHandler { }
            }
            namespace Orders { public class DropHandler { } }
            public class NoneHandler { }
            """);
        Compile("User", "public class U { App.Orders.IUsed _i; App.Orders.ShipHandler _s; }", "Names");

        Check(compilation, ["Rules"], """
            4 arch.drop-suffix: public class Pay; App.PayHandler is named Pay, without the suffix Handler
            8 arch.drop-interface-prefix: public interface OrdersMutant; App.Orders.IOrders is named OrdersMutant, without the prefix I (stands for 2 similar types)
            14 arch.drop-suffix: public class CancelMutant; App.Orders.CancelHandler`1 is named CancelMutant, without the suffix Handler (stands for 3 similar types)
            14 arch.move-namespace: public class CancelHandler /* in namespace App */; App.Orders.CancelHandler`1 is in namespace App instead of App.Orders (stands for 2 similar types)
            23 arch.drop-suffix: public class Drop; Orders.DropHandler is named Drop, without the suffix Handler
            24 arch.drop-suffix: public class None; NoneHandler is named None, without the suffix Handler
            """);
    }

    [Fact]
    public void Layers_through_every_kind_of_use()
    {
        CSharpCompilation compilation = Compile("Layers", """
            namespace App.Core
            {
                public class Clock { public static int Now; public static T Get<T>() => default!; public class Nested { } }
                public class Generic<T> { }
                public interface IPort { }
                public class CoreAttribute : System.Attribute { }
            }
            namespace App.Core.Deep { public class Inner { public Clock? C() => null; } }
            namespace App.Data
            {
                public class Store { public App.Core.Clock.Nested? A() => null; }
                public class Unused { public int B() => 1; }
            }
            namespace App.ByBase { public class T : App.Core.Clock { } }
            namespace App.ByInterface { public class T : App.Core.IPort { } }
            namespace App.ByAttribute { [App.Core.Core] public class T { public int B() => 1; } }
            namespace App.ByMethodAttribute { public class T { [App.Core.Core] public int B() => 1; } }
            namespace App.ByConstraint { public class T<A> where A : App.Core.IPort { public int B() => 1; } }
            namespace App.ByField { public class T { App.Core.Clock[]? _c; } }
            namespace App.ByParameter { public class T { public int B(System.Func<App.Core.Clock> c) => 1; } }
            namespace App.ByLocal { public class T { public int B() { App.Core.Clock? c = null; return c == null ? 1 : 2; } } }
            namespace App.ByFieldUse { public class T { public int B() => App.Core.Clock.Now; } }
            namespace App.ByTypeArgument { public class T { public object? B() => App.Data.Store.Equals(null, null) ? null : System.Array.Empty<App.Core.Clock>(); } }
            namespace App.ByTypeOf { public class T { public object B() => typeof(App.Core.Generic<>); } }
            namespace App.ByNested { public class T { class N : App.Core.Clock { } } }
            namespace App.Web { public class Page { public object? Show() => new App.Data.Store().A(); } public interface INone { } }
            namespace App.Top { public class Main { public object? Show() => new App.Web.Page().Show(); } }
            namespace App.Alone { public class T { public int B() => 1; } }
            public class Global { public int C() => App.Core.Clock.Now; }
            """);

        Check(compilation, [], """
            3 arch.reverse-dependency: public class Clock /* uses App.ByAttribute.T */; App.Core.Clock uses App.ByAttribute.T, although App.ByAttribute already uses App.Core
            3 arch.reverse-dependency: public class Clock /* uses App.ByBase.T */; App.Core.Clock uses App.ByBase.T, although App.ByBase already uses App.Core
            3 arch.reverse-dependency: public class Clock /* uses App.ByField.T */; App.Core.Clock uses App.ByField.T, although App.ByField already uses App.Core
            3 arch.reverse-dependency: public class Clock /* uses App.ByFieldUse.T */; App.Core.Clock uses App.ByFieldUse.T, although App.ByFieldUse already uses App.Core
            3 arch.reverse-dependency: public class Clock /* uses App.ByInterface.T */; App.Core.Clock uses App.ByInterface.T, although App.ByInterface already uses App.Core
            3 arch.reverse-dependency: public class Clock /* uses App.ByLocal.T */; App.Core.Clock uses App.ByLocal.T, although App.ByLocal already uses App.Core
            3 arch.reverse-dependency: public class Clock /* uses App.ByMethodAttribute.T */; App.Core.Clock uses App.ByMethodAttribute.T, although App.ByMethodAttribute already uses App.Core
            3 arch.reverse-dependency: public class Clock /* uses App.ByNested.T */; App.Core.Clock uses App.ByNested.T, although App.ByNested already uses App.Core
            3 arch.reverse-dependency: public class Clock /* uses App.ByParameter.T */; App.Core.Clock uses App.ByParameter.T, although App.ByParameter already uses App.Core
            3 arch.reverse-dependency: public class Clock /* uses App.ByTypeArgument.T */; App.Core.Clock uses App.ByTypeArgument.T, although App.ByTypeArgument already uses App.Core
            3 arch.reverse-dependency: public class Clock /* uses App.ByTypeOf.T */; App.Core.Clock uses App.ByTypeOf.T, although App.ByTypeOf already uses App.Core
            3 arch.reverse-dependency: public class Clock /* uses App.Data.Store */; App.Core.Clock uses App.Data.Store, although App.Data already uses App.Core
            3 arch.reverse-dependency: public class Clock /* uses App.Web.Page */; App.Core.Clock uses App.Web.Page, although App.Web already uses App.Core
            5 arch.drop-interface-prefix: public interface Port; App.Core.IPort is named Port, without the prefix I
            11 arch.reverse-dependency: public class Store /* uses App.Web.Page */; App.Data.Store uses App.Web.Page, although App.Web already uses App.Data
            26 arch.reverse-dependency: public class Page /* uses App.Top.Main */; App.Web.Page uses App.Top.Main, although App.Top already uses App.Web
            26 arch.drop-interface-prefix: public interface None; App.Web.INone is named None, without the prefix I
            27 arch.skip-layer: public class Main /* uses App.Core.Clock */; App.Top.Main uses App.Core.Clock, which it used only through App.Web
            27 arch.skip-layer: public class Main /* uses App.Data.Store */; App.Top.Main uses App.Data.Store, which it used only through App.Web
            """, ArchitectureMutators.PeerDependency);
    }

    [Fact]
    public void Peers_share_a_layer_and_do_not_reach_each_other()
    {
        CSharpCompilation compilation = Compile("Peers", """
            namespace App.Core { public class Clock { public static int Now; } }
            namespace App.Orders { public class Cart { public int A() => App.Core.Clock.Now; } }
            namespace App.Orders.Rules { public class Rule { public int A() => App.Core.Clock.Now; } }
            namespace App.Billing { public interface IBill { } public class Bill<T> { public int A() => App.Core.Clock.Now; } public class Payment { } }
            namespace App.Web { public class Page { public int A() => App.Core.Clock.Now + new App.Middle.M().A(); } }
            namespace App.Middle { public class M { public int A() => new App.Bottom.B().A(); } }
            namespace App.Bottom { public class B { public int A() => App.Core.Clock.Now + new App.Middle.M().GetHashCode(); } }
            namespace App.Alone { public class T { public int A() => 1; } }
            """);

        Check(compilation, [], """
            1 arch.reverse-dependency: public class Clock /* uses App.Bottom.B */; App.Core.Clock uses App.Bottom.B, although App.Bottom already uses App.Core
            1 arch.reverse-dependency: public class Clock /* uses App.Orders.Cart */; App.Core.Clock uses App.Orders.Cart, although App.Orders already uses App.Core
            1 arch.reverse-dependency: public class Clock /* uses App.Orders.Rules.Rule */; App.Core.Clock uses App.Orders.Rules.Rule, although App.Orders.Rules already uses App.Core
            1 arch.reverse-dependency: public class Clock /* uses App.Web.Page */; App.Core.Clock uses App.Web.Page, although App.Web already uses App.Core
            2 arch.peer-dependency: public class Cart /* uses App.Billing.IBill */; App.Orders.Cart uses App.Billing.IBill, which had nothing to do with it
            2 arch.peer-dependency: public class Cart /* uses App.Bottom.B */; App.Orders.Cart uses App.Bottom.B, which had nothing to do with it
            2 arch.peer-dependency: public class Cart /* uses App.Web.Page */; App.Orders.Cart uses App.Web.Page, which had nothing to do with it
            3 arch.peer-dependency: public class Rule /* uses App.Billing.IBill */; App.Orders.Rules.Rule uses App.Billing.IBill, which had nothing to do with it
            3 arch.peer-dependency: public class Rule /* uses App.Bottom.B */; App.Orders.Rules.Rule uses App.Bottom.B, which had nothing to do with it
            3 arch.peer-dependency: public class Rule /* uses App.Web.Page */; App.Orders.Rules.Rule uses App.Web.Page, which had nothing to do with it
            4 arch.drop-interface-prefix: public interface Bill; App.Billing.IBill is named Bill, without the prefix I
            4 arch.peer-dependency: public class Bill /* uses App.Bottom.B */; App.Billing.Bill`1 uses App.Bottom.B, which had nothing to do with it
            4 arch.peer-dependency: public class Bill /* uses App.Orders.Cart */; App.Billing.Bill`1 uses App.Orders.Cart, which had nothing to do with it
            4 arch.peer-dependency: public class Bill /* uses App.Orders.Rules.Rule */; App.Billing.Bill`1 uses App.Orders.Rules.Rule, which had nothing to do with it
            4 arch.peer-dependency: public class Bill /* uses App.Web.Page */; App.Billing.Bill`1 uses App.Web.Page, which had nothing to do with it
            5 arch.peer-dependency: public class Page /* uses App.Billing.IBill */; App.Web.Page uses App.Billing.IBill, which had nothing to do with it
            5 arch.peer-dependency: public class Page /* uses App.Orders.Cart */; App.Web.Page uses App.Orders.Cart, which had nothing to do with it
            5 arch.peer-dependency: public class Page /* uses App.Orders.Rules.Rule */; App.Web.Page uses App.Orders.Rules.Rule, which had nothing to do with it
            5 arch.skip-layer: public class Page /* uses App.Bottom.B */; App.Web.Page uses App.Bottom.B, which it used only through App.Middle
            6 arch.reverse-dependency: public class M /* uses App.Web.Page */; App.Middle.M uses App.Web.Page, although App.Web already uses App.Middle
            6 arch.skip-layer: public class M /* uses App.Core.Clock */; App.Middle.M uses App.Core.Clock, which it used only through App.Bottom
            7 arch.peer-dependency: public class B /* uses App.Billing.IBill */; App.Bottom.B uses App.Billing.IBill, which had nothing to do with it
            7 arch.peer-dependency: public class B /* uses App.Orders.Cart */; App.Bottom.B uses App.Orders.Cart, which had nothing to do with it
            7 arch.peer-dependency: public class B /* uses App.Orders.Rules.Rule */; App.Bottom.B uses App.Orders.Rules.Rule, which had nothing to do with it
            """);
    }

    [Fact]
    public void Other_projects_and_packages()
    {
        Compile("Package", "namespace Lib { public class P { } } namespace Package.Api { public class Q { } public class A { } public class A<T> { } internal class B { } }");
        Compile("Internal", "namespace Lib { class P { } } public class NoNamespace { }");
        Compile("OwnPackage", "namespace Own { public class O { } }");
        Compile("Below", "namespace Below { public class B { } }");
        CSharpCompilation compilation = Compile("Subject", """
            namespace App
            {
                public interface INone { }
                public class Service { public Below.B? B() => null; public Own.O? O() => null; }
                public class Another { public int B() => 1; }
            }
            """, "Below", "OwnPackage");
        Compile("Sibling", "namespace Sibling { public struct S { public Lib.P? P; public NoNamespace? N; public Own.O? O; } }", "Package", "Internal", "OwnPackage");
        Compile("Above", "namespace Above { public class A { public App.Service? S; } }", "Subject");
        Compile("Higher", "namespace Higher { public class H { public Above.A? A; } }", "Above");
        Compile("xunit.core", "namespace Xunit { public class Fact { } }");
        Compile("Helper", "namespace Helper { public class H { public Xunit.Fact? F; } }", "xunit.core");
        Compile("Rules", "namespace Rules { public class R { public Sibling.S S; } }", "Sibling");
        Compile("Fixtures", "namespace Fixtures { public class F { public Rules.R? R; } }", "Rules");
        Compile("Unknown", "namespace Unknown { public class U { } }");
        File.WriteAllText(Path.Combine(_directory, "native.dll"), "no assembly");
        WriteDependencies("Rules", ["Subject", "Sibling", "Above", "Higher", "Below", "Helper", "Fixtures", "Rules", "Gone"], ["Package", "Internal", "OwnPackage", "xunit.core"]);
        File.WriteAllText(Path.Combine(_directory, "Broken.deps.json"), "{");
        File.WriteAllText(Path.Combine(_directory, "Empty.deps.json"), "{}");
        File.WriteAllText(Path.Combine(_directory, "Wrong.deps.json"), "[]");

        Check(compilation, ["Broken", "Empty", "Wrong", "Missing", "Rules"], """
            3 arch.drop-interface-prefix: public interface None; App.INone is named None, without the prefix I
            5 arch.dependent-dependency: public class Another /* uses Above.A */; App.Another uses Above.A of Above, a project that depends on this one
            5 arch.dependent-dependency: public class Another /* uses Higher.H */; App.Another uses Higher.H of Higher, a project that depends on this one
            5 arch.package-dependency: public class Another /* uses Package.Api.A */; App.Another uses Package.Api.A of Package, a package only other projects use
            5 arch.sibling-dependency: public class Another /* uses Sibling.S */; App.Another uses Sibling.S of Sibling, another project it has nothing to do with
            """);
    }

    [Fact]
    public void Nothing_to_find_gives_no_copies()
    {
        CSharpCompilation plain = Compile("Plain", "namespace App { public class A { } }");
        CSharpCompilation named = Compile("Named", "namespace App { public interface IThing { } }");
        (int, bool) Generate(CSharpCompilation compilation, params string[] exclude)
        {
            var filter = new MutationFilter { Profile = MutatorProfile.Strong, ExcludeMutators = exclude };
            (List<Mutant> mutants, IAssemblyVariants? variants) = ArchitectureEngine.Generate(
                compilation, Path.Combine(_directory, compilation.AssemblyName + ".dll"), [], new FileFilter(null, filter), MutatorSelection.For(filter), TestCompiler.Comments(compilation), 1, TestContext.Current.CancellationToken);
            return (mutants.Count, variants is null);
        }

        Assert.Equal((0, true), Generate(plain));
        Assert.Equal((1, false), Generate(named));
        Assert.Equal((0, true), Generate(named, "arch.*"));
    }

    [Fact]
    public void A_file_that_is_no_assembly_has_no_architecture_tests()
    {
        string native = Path.Combine(_directory, "native.dll");
        File.WriteAllText(native, "no assembly");

        Assert.True(ArchitectureTests.Find(native).IsEmpty);
        Assert.True(ArchitectureTests.Find(Path.Combine(_directory, "missing.dll")).IsEmpty);
    }
}

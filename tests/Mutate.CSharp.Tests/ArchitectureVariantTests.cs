using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MutateNet.Core;
using MutateNet.CSharp.Architecture;
using MutateNet.CSharp.Mutators;

namespace MutateNet.CSharp.Tests;

/// <summary>What each architecture mutant changes in its copy of the assembly, and nothing else; its key; and when it is left out.</summary>
public sealed class ArchitectureVariantTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("mutate-arch-variant-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Dll(string assembly) => Path.Combine(_directory, assembly + ".dll");

    private CSharpCompilation Compile(string assembly, string source, params string[] references) => Compile(assembly, [("A.cs", source)], [.. references.Select(Dll)]);

    private CSharpCompilation Compile(string assembly, (string Path, string Text)[] sources, string[] references, DebugInformationFormat? symbols = null)
    {
        CSharpCompilation compilation = TestCompiler.Compile("class Empty;").RemoveAllSyntaxTrees().WithAssemblyName(Path.GetFileName(assembly))
            .AddReferences(references.Select(r => MetadataReference.CreateFromFile(r)))
            .AddSyntaxTrees(sources.Select(s => CSharpSyntaxTree.ParseText(s.Text.ReplaceLineEndings("\n"), new CSharpParseOptions(LanguageVersion.Preview), s.Path, System.Text.Encoding.UTF8, Token)));
        Directory.CreateDirectory(Path.GetDirectoryName(Dll(assembly))!);
        using FileStream pe = File.Create(Dll(assembly));
        using FileStream? pdb = symbols is null ? null : File.Create(Path.ChangeExtension(Dll(assembly), ".pdb"));
        EmitResult emit = compilation.Emit(pe, pdb, options: symbols is { } format ? new EmitOptions(debugInformationFormat: format) : null, cancellationToken: Token);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        return compilation;
    }

    private (List<Mutant> Mutants, IAssemblyVariants? Variants) Generate(CSharpCompilation compilation, string[] only, params string[] tests)
    {
        var filter = new MutationFilter { Profile = MutatorProfile.Strong };
        return ArchitectureEngine.Generate(
            compilation, Dll(compilation.AssemblyName!), [.. tests.Select(Dll)], new FileFilter(null, filter), id => only.Contains(id), TestCompiler.Comments(compilation), 1, Token);
    }

    /// <summary>An assembly's design as lines, down to the types its methods load.</summary>
    private static string[] Describe(byte[] assembly)
    {
        using var module = ModuleDefinition.ReadModule(new MemoryStream(assembly));
        return
        [
            .. module.AssemblyReferences.Select(r => $"reference {r.FullName}"),
            .. module.GetTypes().Where(t => t.Name != "<Module>").SelectMany(t => (string[])
            [
                $"type {t.FullName} {(t.IsPublic ? "public" : "internal")}{(t.IsSealed ? " sealed" : "")}",
                .. t.CustomAttributes.Select(a => $"{t.FullName} [{a.AttributeType.Name}]"),
                .. t.Fields.Select(f => $"{t.FullName}.{f.Name}{(f.IsInitOnly ? " readonly" : "")}"),
                .. t.Methods.Where(m => m.HasBody).Select(m => $"{t.FullName}.{m.Name}: {string.Join(' ', m.Body.Instructions.Select(i => i.OpCode.Code == Code.Ldtoken ? $"ldtoken({((TypeReference)i.Operand).FullName})" : i.OpCode.Name))}"),
            ]),
        ];
    }

    /// <summary>What is only in the copy (+) and what is only in the original (-).</summary>
    private string Difference(CSharpCompilation compilation, IAssemblyVariants variants, int id)
    {
        string[] before = Describe(File.ReadAllBytes(Dll(compilation.AssemblyName!)));
        string[] after = Describe(variants.Create(id, Dll(compilation.AssemblyName!)).Assembly);
        return string.Join('\n', [.. before.Except(after).Select(l => "- " + l), .. after.Except(before).Select(l => "+ " + l)]);
    }

    private string Differences(CSharpCompilation compilation, (List<Mutant> Mutants, IAssemblyVariants? Variants) found) =>
        string.Join('\n', found.Mutants.Select(m => $"{m.MutatorId}\n{Difference(compilation, found.Variants!, m.Id)}"));

    private static readonly string[] s_all = [.. ArchitectureMutators.Descriptors.Select(d => d.Id)];

    [Fact]
    public void A_copy_differs_only_in_what_its_mutant_says()
    {
        CSharpCompilation compilation = Compile("Copies", """
            namespace App.Models
            {
                public class Mark : System.Attribute { }
                [Mark] public sealed class Money { private static int s_n; private readonly int _cents = 1, _more = 2; public int Cents() => _cents + _more + s_n; }
                [Mark, Mark2] internal class OpenOne { static int s_n; }
                public class Mark2 : System.Attribute { }
                internal class OtherOne { public int Third() => 3; }
            }
            namespace App.Web { public struct Page { public int Show() => new App.Models.Money().Cents(); } }
            """);

        Assert.Equal(
            """
            arch.reverse-dependency
            - App.Models.Mark..ctor: ldarg.0 call nop ret
            + App.Models.Mark..ctor: ldtoken(App.Web.Page) pop ldarg.0 call nop ret
            arch.make-mutable
            - App.Models.Money._cents readonly
            + App.Models.Money._cents
            arch.remove-attribute
            - App.Models.Money [Mark]
            arch.unseal
            - type App.Models.Money public sealed
            + type App.Models.Money public
            arch.drop-suffix
            - type App.Models.OpenOne internal
            - App.Models.OpenOne [Mark]
            - App.Models.OpenOne [Mark2]
            - App.Models.OpenOne.s_n
            - App.Models.OpenOne..ctor: ldarg.0 call nop ret
            + type App.Models.Open internal
            + App.Models.Open [Mark]
            + App.Models.Open [Mark2]
            + App.Models.Open.s_n
            + App.Models.Open..ctor: ldarg.0 call nop ret
            arch.make-public
            - type App.Models.OpenOne internal
            + type App.Models.OpenOne public
            arch.move-namespace
            - type App.Models.OpenOne internal
            - App.Models.OpenOne [Mark]
            - App.Models.OpenOne [Mark2]
            - App.Models.OpenOne.s_n
            - App.Models.OpenOne..ctor: ldarg.0 call nop ret
            + type App.OpenOne internal
            + App.OpenOne [Mark]
            + App.OpenOne [Mark2]
            + App.OpenOne.s_n
            + App.OpenOne..ctor: ldarg.0 call nop ret
            """.ReplaceLineEndings("\n"),
            Differences(compilation, Generate(compilation, s_all)));
    }

    [Fact]
    public void A_generic_type_keeps_its_arity_when_it_gets_another_name()
    {
        CSharpCompilation compilation = Compile("Generic", "#nullable disable\npublic interface IStore<T, U> { } public class MoneyService<T> { } public class OtherService<T> { }");

        Assert.Equal(
            """
            arch.drop-interface-prefix
            - type IStore`2 public
            + type Store`2 public
            arch.drop-suffix
            - type MoneyService`1 public
            - MoneyService`1..ctor: ldarg.0 call nop ret
            + type Money`1 public
            + Money`1..ctor: ldarg.0 call nop ret
            """.ReplaceLineEndings("\n"),
            Differences(compilation, Generate(compilation, [ArchitectureMutators.DropSuffix, ArchitectureMutators.DropInterfacePrefix])));
    }

    [Fact]
    public void A_use_goes_into_a_method_of_the_type_and_the_copy_still_runs()
    {
        CSharpCompilation compilation = Compile("Uses", """
            namespace App.Low
            {
                public class A { public A() { } static A() { } public int Plain() => 1; public int Other() => 2; }
            }
            namespace App.Mid { public class OnlyConstructor { static int s_n = new App.Low.A().Plain(); int _x = 1; public OnlyConstructor(int a) { System.Func<int> f = () => _x + a; s_n += f(); } } }
            namespace App.High { public class Top { public object Make() => new App.Mid.OnlyConstructor(1); } }
            """);
        (List<Mutant> mutants, IAssemblyVariants? variants) = Generate(compilation, [ArchitectureMutators.ReverseDependency]);

        Assert.Equal(["App.Low.A", "App.Mid.OnlyConstructor"], mutants.Select(m => m.Description.Split(' ')[0]));
        Assert.Contains("+ App.Low.A.Plain: ldtoken(App.Mid.OnlyConstructor) pop ldc.i4.1 ret", Difference(compilation, variants!, 1), StringComparison.Ordinal);
        string constructor = Difference(compilation, variants!, 2);
        Assert.Equal(2, constructor.Split('\n').Length);
        Assert.Contains("OnlyConstructor..ctor: ldtoken(App.High.Top) pop ", constructor, StringComparison.Ordinal);

        for (int id = 1; id <= 2; id++)
        {
            var context = new AssemblyLoadContext("variant", isCollectible: true);
            Assembly loaded = context.LoadFromStream(new MemoryStream(variants!.Create(id, Dll("Uses")).Assembly));
            Assert.Equal(1, loaded.GetType("App.Low.A")!.GetMethod("Plain")!.Invoke(Activator.CreateInstance(loaded.GetType("App.Low.A")!), null));
            Assert.NotNull(loaded.GetType("App.High.Top")!.GetMethod("Make")!.Invoke(Activator.CreateInstance(loaded.GetType("App.High.Top")!), null));
            context.Unload();
        }
    }

    [Fact]
    public void A_use_of_another_assembly_adds_its_reference_once()
    {
        // Signed with a public key only, so that the reference has a token.
        CSharpCompilation sibling = Compile("Sibling", "[assembly: System.Reflection.AssemblyVersion(\"1.2.3.4\")] namespace Sibling { public struct S { } }");
        byte[] key = typeof(Uri).Assembly.GetName().GetPublicKey()!;
        sibling = sibling.WithOptions(sibling.Options.WithCryptoPublicKey([.. key]).WithDelaySign(true));
        Assert.True(sibling.Emit(Dll("Sibling"), cancellationToken: Token).Success);
        CSharpCompilation compilation = Compile("Subject", "namespace App { public class Service { public int A() => 1; } }");
        Compile("Rules", "public class R { Sibling.S _s; App.Service? _a; }", "Sibling", "Subject");
        File.WriteAllText(
            Path.Combine(_directory, "Rules.deps.json"),
            """
            { "targets": { "net": { "Subject/1.0.0": { "runtime": { "Subject.dll": {} } }, "Sibling/1.0.0": { "runtime": { "Sibling.dll": {} } }, "Rules/1.0.0": { "runtime": { "Rules.dll": {} } } } },
              "libraries": { "Subject/1.0.0": { "type": "project" }, "Sibling/1.0.0": { "type": "project" }, "Rules/1.0.0": { "type": "project" } } }
            """);

        (List<Mutant> mutants, IAssemblyVariants? variants) = Generate(compilation, [ArchitectureMutators.SiblingDependency], "Rules");

        Assert.Single(mutants);
        string token = string.Concat(typeof(Uri).Assembly.GetName().GetPublicKeyToken()!.Select(b => b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(
            $"""
            - App.Service.A: ldc.i4.1 ret
            + reference Sibling, Version=1.2.3.4, Culture=neutral, PublicKeyToken={token}
            + App.Service.A: ldtoken(Sibling.S) pop ldc.i4.1 ret
            """.ReplaceLineEndings("\n"),
            Difference(compilation, variants!, 1));
        // Each copy starts from the original.
        Assert.Equal(variants!.Create(1, Dll("Subject")).Assembly, variants.Create(1, Dll("Subject")).Assembly);
        // And is another module than it, always the same one.
        using var original = ModuleDefinition.ReadModule(Dll("Subject"));
        using var copy = ModuleDefinition.ReadModule(new MemoryStream(variants.Create(1, Dll("Subject")).Assembly));
        Assert.NotEqual(original.Mvid, copy.Mvid);
    }

    [Theory]
    [InlineData(DebugInformationFormat.PortablePdb)]
    [InlineData(null)]
    public void A_copy_keeps_portable_symbols(DebugInformationFormat? format)
    {
        CSharpCompilation compilation = Compile("Symbols", [("A.cs", "public sealed class Money { public int Cents() { return 1; } }")], [], format);
        (_, IAssemblyVariants? variants) = Generate(compilation, [ArchitectureMutators.Unseal]);

        (byte[] assembly, byte[]? symbols) = variants!.Create(1, Dll("Symbols"));

        Assert.Equal(format is null, symbols is null);
        using var pe = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(assembly));
        Assert.Equal(format is null, pe.ReadDebugDirectory().IsEmpty);
        if (symbols is not null)
        {
            using var module = ModuleDefinition.ReadModule(new MemoryStream(assembly), new ReaderParameters { ReadSymbols = true, SymbolReaderProvider = new PortablePdbReaderProvider(), SymbolStream = new MemoryStream(symbols) });
            Assert.Equal([1, 1, 1], module.GetType("Money").Methods.Single(m => m.Name == "Cents").DebugInformation.SequencePoints.Select(p => p.StartLine));
        }
    }

    [Fact]
    public void Symbols_that_are_not_portable_are_left_out()
    {
        CSharpCompilation compilation = Compile("Symbols", "public sealed class Money { }");
        File.WriteAllText(Path.Combine(_directory, "Symbols.pdb"), "Microsoft C/C++ MSF 7.00");
        (_, IAssemblyVariants? variants) = Generate(compilation, [ArchitectureMutators.Unseal]);

        (byte[] assembly, byte[]? symbols) = variants!.Create(1, Dll("Symbols"));

        Assert.Null(symbols);
        Assert.Contains("type Money public", Describe(assembly));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Referenced_assemblies_are_found_where_the_compiler_found_them_or_next_to_the_assembly(bool where)
    {
        // The value of an attribute's enum argument can only be read with the enum's definition.
        Compile("libraries/Kinds", "namespace Kinds { public enum Kind : long { One, Two } public class KindAttribute(Kind kind) : System.Attribute { public Kind Value => kind; } }");
        string library = Dll("libraries/Kinds");
        CSharpCompilation compilation = Compile("Subject", [("A.cs", "[Kinds.Kind(Kinds.Kind.Two)] public sealed class Money { }")], [library]);
        if (!where)
        {
            File.Move(library, Dll("Kinds"));
        }

        (_, IAssemblyVariants? variants) = Generate(compilation, [ArchitectureMutators.Unseal]);

        Assert.Equal("- type Money public sealed\n+ type Money public", Difference(compilation, variants!, 1));
    }

    [Fact]
    public void Keys_are_the_same_in_every_version_and_for_every_order_of_the_design()
    {
        // The result cache finds a mutant by its key, so a key that changes throws every saved verdict away.
        const string Head = "using System; namespace App { public interface IA { } public interface IB { } public class MarkAttribute : Attribute { } public class NoteAttribute : Attribute { } ";
        string One(string source) => string.Join(' ', Generate(Compile("Keys", Head + source + " }"), [ArchitectureMutators.Unseal, ArchitectureMutators.ReverseDependency]).Mutants.Select(m => m.Key.ToString()));
        const string Original = "[Mark, Note] public sealed class Money : IA, IB { public int A; internal int B; public void M() => Console.WriteLine(new Used().N()); void N() => new Other(); } public class Used { public int N() => 1; } public class Other { }";

        string key = One(Original);

        Assert.Equal("8b335da5f955e6cfd11fc31abc8a56e7", key);
        Assert.Equal(key, One("public class Other { } public class Used { public int N() => 1; } [Note, Mark] public sealed class Money : IB, IA { void N() => new Other(); public void M() => Console.WriteLine(new Used().N()); internal int B; public int A; }"));

        // Everything a rule can read is part of it.
        (string From, string To)[] changes =
        [
            ("class Other { }", "class Another { }"), ("public class Other", "internal class Other"), ("Other { }", "Other : Used { }"),
            ("Money : IA, IB", "Money : IA"), ("[Mark, Note]", "[Mark]"), ("int A;", "int C;"), ("internal int B", "private int B"),
            ("void N() =>", "void O() =>"), (" void N() =>", " internal void N() =>"), ("new Other();", "new Used();"), ("Console.WriteLine(new Used().N())", "new Used().N()"),
        ];
        foreach ((string from, string to) in changes)
        {
            Assert.NotEqual(key, One(Original.Replace(from, to, StringComparison.Ordinal).Replace("new Other()", to.Contains("Another", StringComparison.Ordinal) ? "new Another()" : "new Other()", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void Without_an_enabled_mutator_the_assembly_is_not_even_read()
    {
        CSharpCompilation compilation = Compile("Unread", "public sealed class Money { }");
        File.Delete(Dll("Unread"));

        (List<Mutant> mutants, IAssemblyVariants? variants) = Generate(compilation, []);

        Assert.Empty(mutants);
        Assert.Null(variants);
    }

    private static string Lines(List<Mutant> mutants) => string.Join('\n', mutants.Select(m => $"{m.FilePath}:{m.Location.StartLine} {m.MutatorId} {m.Description}"));

    [Fact]
    public void Each_mutator_can_be_on_alone()
    {
        CSharpCompilation compilation = Compile("Alone", """
            using App.Core;
            namespace App.Core { public class C { public int A() => 1; } }
            namespace App.Mid { public class M { public int A() => new C().A(); } }
            namespace App.Top { public class T { public int A() => new App.Mid.M().A(); } }
            namespace App.Peer { public class P { public int A() => new C().A(); } }
            """);

        Assert.Equal("A.cs:4 arch.skip-layer App.Top.T uses App.Core.C, which it used only through App.Mid", Lines(Generate(compilation, [ArchitectureMutators.SkipLayer]).Mutants));
        Assert.Equal(
            "A.cs:2 arch.reverse-dependency App.Core.C uses App.Mid.M, although App.Mid already uses App.Core\n"
            + "A.cs:2 arch.reverse-dependency App.Core.C uses App.Peer.P, although App.Peer already uses App.Core\n"
            + "A.cs:3 arch.reverse-dependency App.Mid.M uses App.Top.T, although App.Top already uses App.Mid",
            Lines(Generate(compilation, [ArchitectureMutators.ReverseDependency]).Mutants));
        Assert.Equal(
            "A.cs:3 arch.peer-dependency App.Mid.M uses App.Peer.P, which had nothing to do with it\n"
            + "A.cs:5 arch.peer-dependency App.Peer.P uses App.Mid.M, which had nothing to do with it",
            Lines(Generate(compilation, [ArchitectureMutators.PeerDependency]).Mutants));
    }

    [Fact]
    public void Two_layers_are_linked_once_however_many_ways_there_are()
    {
        CSharpCompilation compilation = Compile("Ways", """
            namespace App.User { public class U { public int A() => new App.L1.M().A() + new App.L2.M().A() + new App.L3.M().A(); } }
            namespace App.L1 { public class M { public int A() => new App.DeepX.D().A(); } }
            namespace App.L2 { public class M { public int A() => new App.Deep.D().A(); } }
            namespace App.L3 { public class M { public int A() => new App.Deep.D().A() + new App.Deep.E().A(); } }
            namespace App.Deep { public class A { public int B() => 1; } public class D { public int A() => 1; } public class E { public int A() => 1; } }
            namespace App.DeepX { public class D { public int A() => 1; } }
            namespace App.Elsewhere { public class M { public int A() => new App.Deep.A().B(); } }
            """);

        Assert.Equal(
            "A.cs:1 arch.skip-layer App.User.U uses App.Deep.D, which it used only through App.L2\n"
            + "A.cs:1 arch.skip-layer App.User.U uses App.DeepX.D, which it used only through App.L1",
            Lines(Generate(compilation, [ArchitectureMutators.SkipLayer]).Mutants));
    }

    [Fact]
    public void Namespaces_that_only_start_alike_are_different_layers()
    {
        CSharpCompilation compilation = Compile("Alike", """
            namespace App.Order { public class Low { } }
            namespace App.Orders { public class High { public object A() => new App.Order.Low(); } }
            namespace Web.Pages { public class Low { } }
            namespace Web.Page { public class High { public object A() => new Web.Pages.Low(); } }
            namespace Web.Page.Parts { public class Part { public object A() => new High(); } }
            """);

        Assert.Equal(
            "A.cs:1 arch.reverse-dependency App.Order.Low uses App.Orders.High, although App.Orders already uses App.Order\n"
            + "A.cs:3 arch.reverse-dependency Web.Pages.Low uses Web.Page.High, although Web.Page already uses Web.Pages",
            Lines(Generate(compilation, [ArchitectureMutators.ReverseDependency]).Mutants));
    }

    [Fact]
    public void A_cycle_of_layers_can_be_closed_and_skipped()
    {
        // From A to C there is both a reversal (C uses A) and a skip (over B).
        CSharpCompilation compilation = Compile("Cycle", """
            namespace App.A { public class T { public int A() => App.B.T.N(); public static int N() => 1; } }
            namespace App.B { public class T { public static int N() => App.C.T.N(); } }
            namespace App.C { public class T { public static int N() => App.A.T.N(); } }
            namespace App.Cx { public class T { public static int N() => App.C.T.N(); } }
            """);

        Assert.Equal(
            """
            A.cs:1 arch.reverse-dependency App.A.T uses App.C.T, although App.C already uses App.A
            A.cs:1 arch.skip-layer App.A.T uses App.C.T, which it used only through App.B
            A.cs:2 arch.reverse-dependency App.B.T uses App.A.T, although App.A already uses App.B
            A.cs:2 arch.skip-layer App.B.T uses App.A.T, which it used only through App.C
            A.cs:3 arch.reverse-dependency App.C.T uses App.B.T, although App.B already uses App.C
            A.cs:3 arch.reverse-dependency App.C.T uses App.Cx.T, although App.Cx already uses App.C
            A.cs:3 arch.skip-layer App.C.T uses App.B.T, which it used only through App.A
            A.cs:4 arch.skip-layer App.Cx.T uses App.A.T, which it used only through App.C
            """.ReplaceLineEndings("\n"),
            Lines(Generate(compilation, [ArchitectureMutators.SkipLayer, ArchitectureMutators.ReverseDependency]).Mutants));
    }

    [Fact]
    public void Attributes_and_interfaces_with_unusual_names()
    {
        CSharpCompilation compilation = Compile("Unusual", """
            namespace Microsoft.CodeAnalysis { public class OwnAttribute : System.Attribute { } }
            namespace App
            {
                public class Tag : System.Attribute { }
                [Tag, Microsoft.CodeAnalysis.Own] public class A { }
                [Tag, Microsoft.CodeAnalysis.Own] public class B { }
                public interface IAx { }
                public interface IZx { }
            }
            namespace App.Orders.Rules { public class PayRule { } public class ShipRule { } }
            """);

        Assert.Equal(
            """
            A.cs:5 arch.remove-attribute App.A has lost its [Tag] attribute (stands for 2 similar types)
            A.cs:7 arch.drop-interface-prefix App.IAx is named Ax, without the prefix I (stands for 2 similar types)
            A.cs:10 arch.move-namespace App.Orders.Rules.PayRule is in namespace App.Orders instead of App.Orders.Rules (stands for 2 similar types)
            """.ReplaceLineEndings("\n"),
            Lines(Generate(compilation, [ArchitectureMutators.RemoveAttribute, ArchitectureMutators.DropInterfacePrefix, ArchitectureMutators.MoveNamespace]).Mutants));
    }

    [Fact]
    public void Suppressed_types_are_passed_over_and_files_come_in_order()
    {
        CSharpCompilation compilation = Compile("Files", [
            ("B.cs", "public sealed\n  class Zebra { }"),
            ("A.cs", """
                // mutate-disable-next-line
                public sealed class Alpha { }
                public sealed class Beta { }
                namespace Off
                {
                    // mutate-disable-next-line arch.unseal
                    public sealed class Gamma { }
                }
                namespace On { public sealed
                    class Delta { } }
                """),
        ], []);

        List<Mutant> mutants = Generate(compilation, [ArchitectureMutators.Unseal]).Mutants;

        Assert.Equal(
            [
                ("A.cs", 3, 3, 1, 25, MutantStatus.Pending, null),
                ("A.cs", 7, 7, 5, 30, MutantStatus.Ignored, "Left out by mutate-disable-next-line (A.cs:6)."),
                ("A.cs", 9, 10, 16, 16, MutantStatus.Pending, null),
            ],
            mutants.Select(m => (m.FilePath, m.Location.StartLine, m.Location.EndLine, m.Location.StartColumn, m.Location.EndColumn, m.Status, m.StatusReason)));

        compilation = Compile("Files", [("B.cs", "namespace B { public sealed class Zebra { } }"), ("A.cs", "namespace A { public sealed class Alpha { } }")], []);
        Assert.Equal(["A.cs", "B.cs"], Generate(compilation, [ArchitectureMutators.Unseal]).Mutants.Select(m => m.FilePath));
    }
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
using MutateNet.Core;
using MutateNet.CSharp.Architecture;
using MutateNet.CSharp.Mutators;

namespace MutateNet.CSharp.Tests;

/// <summary>The arch.* mutators on small assemblies: which mutants there are, and what each changes in its copy.</summary>
public sealed class ArchitectureMutatorTests : IDisposable
{
    private const string Layers = """
        namespace App.Domain { public sealed class Order { public int Id() => 1; } }
        namespace App.Services
        {
            public sealed class PlaceHandler { public int Run() => new App.Domain.Order().Id(); }
            public sealed class CancelHandler { public int Run() => new App.Domain.Order().Id(); }
        }
        namespace App.Web { public class Page { public int Show() => new App.Services.PlaceHandler().Run(); } }
        """;

    private readonly string _directory = Directory.CreateTempSubdirectory("mutate-arch-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Emit(CSharpCompilation compilation)
    {
        string path = Path.Combine(_directory, compilation.AssemblyName + ".dll");
        using FileStream pe = File.Create(path);
        using FileStream pdb = File.Create(Path.ChangeExtension(path, ".pdb"));
        var emit = compilation.Emit(pe, pdb, options: new(debugInformationFormat: Microsoft.CodeAnalysis.Emit.DebugInformationFormat.PortablePdb), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        return path;
    }

    private (List<Mutant> Mutants, Func<Mutant, ModuleDefinition> Open) Generate(string source, MutationFilter? filter = null)
    {
        filter ??= new MutationFilter { Profile = MutatorProfile.Strong };
        CSharpCompilation compilation = TestCompiler.Compile(source);
        string path = Emit(compilation);
        (List<Mutant> mutants, IAssemblyVariants? variants) = ArchitectureEngine.Generate(
            compilation, path, [], new FileFilter(null, filter), MutatorSelection.For(filter), TestCompiler.Comments(compilation), 5, TestContext.Current.CancellationToken);
        return (mutants, mutant => ModuleDefinition.ReadModule(new MemoryStream(variants!.Create(mutant.Id, path).Assembly)));
    }

    private static Mutant Single(List<Mutant> mutants, string id, string description) =>
        Assert.Single(mutants, m => m.MutatorId == id && m.Description.Contains(description, StringComparison.Ordinal));

    [Fact]
    public void A_group_of_similar_types_gets_one_mutant_on_its_first_type()
    {
        (List<Mutant> mutants, Func<Mutant, ModuleDefinition> open) = Generate(Layers);

        Mutant mutant = Single(mutants, ArchitectureMutators.Unseal, "App.Services.");
        Assert.Contains("App.Services.CancelHandler", mutant.Description, StringComparison.Ordinal);
        Assert.Contains("stands for 2", mutant.Description, StringComparison.Ordinal);
        Assert.Equal("public sealed class CancelHandler", mutant.OriginalText);
        Assert.Equal("public class CancelHandler", mutant.ReplacementText);
        Assert.Equal(5, mutant.Location.StartLine);
        Assert.Equal("architecture", mutant.Origin);
        using ModuleDefinition module = open(mutant);
        Assert.False(module.GetType("App.Services.CancelHandler").IsSealed);
        Assert.True(module.GetType("App.Services.PlaceHandler").IsSealed);
    }

    [Fact]
    public void Ids_follow_the_first_one_given_and_every_copy_loads()
    {
        (List<Mutant> mutants, Func<Mutant, ModuleDefinition> open) = Generate(Layers);

        Assert.Equal(Enumerable.Range(5, mutants.Count), mutants.Select(m => m.Id));
        Assert.Equal(mutants.Count, mutants.Select(m => m.Key).Distinct().Count());
        foreach (Mutant mutant in mutants)
        {
            using ModuleDefinition module = open(mutant);
            using var stream = new MemoryStream();
            module.Write(stream);
            var context = new System.Runtime.Loader.AssemblyLoadContext("arch", isCollectible: true);
            stream.Position = 0;
            Assert.NotEmpty(context.LoadFromStream(stream).GetTypes());
            context.Unload();
        }
    }

    [Theory]
    [InlineData(ArchitectureMutators.ReverseDependency, "App.Domain.Order", "App.Services.CancelHandler")]
    [InlineData(ArchitectureMutators.ReverseDependency, "App.Services.CancelHandler", "App.Web.Page")]
    [InlineData(ArchitectureMutators.SkipLayer, "App.Web.Page", "App.Domain.Order")]
    public void Layers_get_the_use_they_should_not_have(string id, string user, string used)
    {
        (List<Mutant> mutants, Func<Mutant, ModuleDefinition> open) = Generate(Layers);

        using ModuleDefinition module = open(Single(mutants, id, $"{user} uses {used}"));

        Assert.Contains(module.GetType(user).Methods.SelectMany(m => m.Body.Instructions), i => (i.Operand as TypeReference)?.FullName == used);
        Assert.Equal(2, mutants.Count(m => m.MutatorId == ArchitectureMutators.ReverseDependency));
        Assert.Single(mutants, m => m.MutatorId == ArchitectureMutators.SkipLayer);
    }

    [Fact]
    public void Peers_that_share_a_layer_get_tied_both_ways()
    {
        (List<Mutant> mutants, _) = Generate("""
            namespace App.Core { public class Clock { public int Now() => 1; } }
            namespace App.Orders { public class Cart { public int A() => new App.Core.Clock().Now(); } }
            namespace App.Billing { public class Bill { public int A() => new App.Core.Clock().Now(); } }
            """);

        Assert.Equal(2, mutants.Count(m => m.MutatorId == ArchitectureMutators.PeerDependency));
    }

    [Fact]
    public void Names_and_namespaces_change_only_for_a_shared_suffix()
    {
        (List<Mutant> mutants, Func<Mutant, ModuleDefinition> open) = Generate(Layers);

        using ModuleDefinition renamed = open(Assert.Single(mutants, m => m.MutatorId == ArchitectureMutators.DropSuffix));
        Assert.NotNull(renamed.GetType("App.Services.Cancel"));
        using ModuleDefinition moved = open(Assert.Single(mutants, m => m.MutatorId == ArchitectureMutators.MoveNamespace));
        Assert.NotNull(moved.GetType("App.CancelHandler"));
        Assert.Null(moved.GetType("App.Services.CancelHandler"));
    }

    [Fact]
    public void Visibility_prefix_immutability_and_attributes()
    {
        (List<Mutant> mutants, Func<Mutant, ModuleDefinition> open) = Generate("""
            namespace App
            {
                public sealed class AuditedAttribute : System.Attribute;
                interface IStore { }
                [Audited] public sealed class Money { private readonly int _cents = 1; public int Cents() => _cents; }
                [Audited] public static class Tools { }
                public class Open { private int _n; public int Next() => ++_n; }
            }
            """);

        Mutant visible = Single(mutants, ArchitectureMutators.MakePublic, "App.IStore");
        Assert.Equal("public interface IStore", visible.ReplacementText);
        using ModuleDefinition madePublic = open(visible);
        Assert.True(madePublic.GetType("App.IStore").IsPublic);
        using ModuleDefinition unprefixed = open(Assert.Single(mutants, m => m.MutatorId == ArchitectureMutators.DropInterfacePrefix));
        Assert.NotNull(unprefixed.GetType("App.Store"));
        using ModuleDefinition mutable = open(Assert.Single(mutants, m => m.MutatorId == ArchitectureMutators.MakeMutable));
        Assert.False(mutable.GetType("App.Money").Fields.Single().IsInitOnly);
        using ModuleDefinition bare = open(Assert.Single(mutants, m => m.MutatorId == ArchitectureMutators.RemoveAttribute));
        Assert.DoesNotContain(bare.GetType("App.Money").CustomAttributes, a => a.AttributeType.Name == "AuditedAttribute");
        // A static class is sealed too, but nobody can unseal it.
        Assert.DoesNotContain(mutants, m => m.MutatorId == ArchitectureMutators.Unseal && m.Description.Contains("Tools", StringComparison.Ordinal));
    }

    [Fact]
    public void The_default_profile_leaves_the_strong_ones_out_and_exclusion_wins()
    {
        (List<Mutant> byDefault, _) = Generate(Layers, MutationFilter.All);
        Assert.Contains(byDefault, m => m.MutatorId == ArchitectureMutators.ReverseDependency);
        Assert.DoesNotContain(byDefault, m => m.MutatorId == ArchitectureMutators.SkipLayer);

        (List<Mutant> none, _) = Generate(Layers, new MutationFilter { ExcludeMutators = ["arch.*"] });
        Assert.Empty(none);
    }

    [Fact]
    public void A_comment_turns_a_type_off()
    {
        (List<Mutant> mutants, _) = Generate("""
            namespace App
            {
                // mutate-disable-next-line arch.unseal
                public sealed class Only { }
            }
            """);

        Assert.Equal(MutantStatus.Ignored, Assert.Single(mutants, m => m.MutatorId == ArchitectureMutators.Unseal).Status);
    }

    [Fact]
    public void Keys_change_with_the_design_and_not_with_a_body()
    {
        MutantKey Key(string source) => Single(Generate(source).Mutants, ArchitectureMutators.Unseal, "App.Domain.Order").Key;

        Assert.Equal(Key(Layers), Key(Layers.Replace("=> 1", "=> 2", StringComparison.Ordinal)));
        Assert.NotEqual(Key(Layers), Key(Layers.Replace("public class Page", "public sealed class Page", StringComparison.Ordinal)));
    }

    [Fact]
    public void Architecture_tests_are_found_through_helpers_fields_and_lambdas()
    {
        CSharpCompilation library = TestCompiler.Compile("namespace NetArchTest.Rules { public static class Types { public static bool Check() => true; } public class Model { } }")
            .WithAssemblyName("NetArchTest.Rules");
        string libraryPath = Emit(library);
        CSharpCompilation tests = CSharpCompilation.Create(
            "Rules",
            [CSharpSyntaxTree.ParseText("""
                using NetArchTest.Rules;
                namespace Rules
                {
                    public class Mixed
                    {
                        private static readonly Model s_model = new Model();
                        public bool Direct() => Types.Check();
                        public bool ThroughAHelper() => Helper.Check();
                        public bool ThroughALambda() => new System.Func<bool>(() => Types.Check())();
                        public async System.Threading.Tasks.Task Async() { await System.Threading.Tasks.Task.Yield(); Types.Check(); }
                        public bool ThroughAField() => s_model != null;
                        public int Ordinary() => 1;
                    }
                    public class Fixture { public Fixture() { Types.Check(); } }
                    public class WithFixture { public WithFixture(Fixture fixture) { } public int Uses() => 1; public class Nested { public bool Inner() => Types.Check(); } }
                    public abstract class Base { public bool Inherited() => Types.Check(); }
                    public class Derived : Base { }
                    static class Helper { public static bool Check() => Types.Check(); }
                }
                """, cancellationToken: TestContext.Current.CancellationToken)],
            [.. library.References, MetadataReference.CreateFromFile(libraryPath)],
            library.Options);

        ArchitectureTests found = ArchitectureTests.Find(Emit(tests));

        Assert.All(
            ["Mixed.Direct", "Mixed.ThroughAHelper", "Mixed.ThroughALambda", "Mixed.Async", "Mixed.ThroughAField(x: 1)", "WithFixture.Uses", "WithFixture+Nested.Inner", "Derived.Inherited"],
            name => Assert.True(found.Contains("Rules." + name), name));
        Assert.False(found.Contains("Rules.Mixed.Ordinary"));
        Assert.True(ArchitectureTests.Find(libraryPath).IsEmpty);
    }
}

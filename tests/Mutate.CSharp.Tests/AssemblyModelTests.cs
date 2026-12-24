using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
using MutateNet.CSharp.Architecture;

namespace MutateNet.CSharp.Tests;

/// <summary>What the architecture mutators know of an assembly and of those beside it.</summary>
public sealed class AssemblyModelTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("mutate-arch-model-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Dll(string name) => Path.Combine(_directory, name + ".dll");

    private string Emit(string assembly, string source, string[]? references = null, string? file = null)
    {
        CSharpCompilation compilation = TestCompiler.Compile("class Empty;").RemoveAllSyntaxTrees().WithAssemblyName(assembly)
            .AddReferences((references ?? []).Select(r => MetadataReference.CreateFromFile(Dll(r))))
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview), cancellationToken: TestContext.Current.CancellationToken));
        string path = file is null ? Dll(assembly) : Path.Combine(_directory, file);
        var emit = compilation.Emit(path, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        return path;
    }

    /// <summary>An assembly with one type, which uses the type of each of the others.</summary>
    private void EmitUser(string assembly, params string[] uses)
    {
        string name = assembly.Replace('.', '_');
        Emit(assembly, $"public class {name}_Type {{ {string.Concat(uses.Select((u, i) => $"public {u.Replace('.', '_')}_Type F{i};"))} }}", uses);
    }

    private void WriteProjects(string tests, params string[] projects) => File.WriteAllText(
        Path.Combine(_directory, tests + ".deps.json"),
        $$"""
        {
          "targets": { "net": { {{string.Join(", ", projects.Select(p => $"\"{p}/1.0.0\": {{ \"runtime\": {{ \"{p}.dll\": {{}} }} }}"))}} } },
          "libraries": { {{string.Join(", ", projects.Select(p => $"\"{p}/1.0.0\": {{ \"type\": \"project\" }}"))}} }
        }
        """);

    private static string Names(IEnumerable<ModuleDefinition> modules) => string.Join(' ', modules.Select(m => m.Assembly.Name.Name));

    [Fact]
    public void A_type_uses_what_its_declaration_and_its_code_name()
    {
        string path = Emit("Uses", """
            using System;
            using System.Collections.Generic;
            class ABase { } interface AFace { } class AMark : Attribute { } class ABound { } class AField { } class ABack { } class AParameter { } class ALocal { } class ATyped { }
            class AOwner { public static AOwned Value; public static int Number; public static AMade Make() => null; public static void Take<T>() { } } class AOwned { } class AMade { } class AArgument { }
            class AElement { } class AKey { } class ANested { } class AOuter { public class Inner { } } class AGeneric<T> { public T Value; }
            class Not { }
            [AMark] class Declared<T> : ABase, AFace where T : ABound { AField _field; [AMark] ABack M(AParameter p) => null; }
            class Coded { void A() { ALocal a = null; } void B(object o) { var x = o is ATyped; } }
            class Reads { static object A() => AOwner.Value; }
            class Number { static int A() => AOwner.Number; }
            class Calls { static object A() => AOwner.Make(); static void B() => AOwner.Take<AArgument>(); }
            class Parts { Dictionary<AKey, AElement[]> _f; class In { ANested _n; } }
            class Deep { AOuter.Inner _i; Deep _self; int A() => new AGeneric<int>().Value; }
            """);

        AssemblyModel model = AssemblyModel.Read(path, []);

        Assert.Equal(
            """
            Declared`1: ABack ABase ABound AFace AField AMark AParameter
            Coded: ALocal ATyped
            Reads: AOwned AOwner
            Number: AOwner
            Calls: AArgument AMade AOwner
            Parts: AElement AKey ANested
            Deep: AGeneric`1 AOuter
            """.ReplaceLineEndings("\n"),
            string.Join('\n', model.Types.SkipWhile(t => t.Name != "Not").Skip(1).Select(t => $"{t.Name}: {string.Join(' ', model.UsedBy(t).Select(u => u.Name).Order(StringComparer.Ordinal))}")));
    }

    [Fact]
    public void Types_the_compiler_made_are_left_out()
    {
        string path = Emit("Made", "class A { object M() => new { X = 1 }; }");
        using (ModuleDefinition module = ModuleDefinition.ReadModule(path))
        {
            Assert.Contains(module.Types, t => t.Name == "<Module>");
            Assert.Contains(module.Types, t => t.Name.StartsWith("<>f__AnonymousType", StringComparison.Ordinal));
        }

        AssemblyModel model = AssemblyModel.Read(path, []);

        Assert.Equal("A", Assert.Single(model.Types).Name);
        Assert.Empty(model.UsedBy(model.Types[0]));
    }

    [Fact]
    public void Assemblies_beside_it_are_siblings_dependents_or_packages()
    {
        EmitUser("Below");
        EmitUser("Core", "Below");
        EmitUser("User2", "Core");
        EmitUser("User1", "User2");
        EmitUser("PackageB");
        EmitUser("PackageA");
        EmitUser("PackageUnused");
        EmitUser("Side2", "PackageB", "Below");
        EmitUser("Side1", "PackageB", "PackageA");
        EmitUser("Tests", "Core");
        EmitUser("Tests.Shared", "Tests");
        WriteProjects("Tests", "User2", "Side2", "Side1", "Below", "User1", "core", "Tests", "Tests.Shared", "Absent");

        AssemblyModel model = AssemblyModel.Read(Dll("Core"), [Dll("Tests")]);

        Assert.Equal("Side1 Side2", Names(model.Siblings));
        Assert.Equal("User1 User2", Names(model.Dependents));
        Assert.Equal("PackageA PackageB", Names(model.Packages));
        Assert.True(model.IsUsedElsewhere(Assert.Single(model.Types)));
        Assert.False(AssemblyModel.Read(Dll("PackageUnused"), []) is var unused && unused.IsUsedElsewhere(unused.Types[0]));
    }

    [Theory]
    [InlineData("xunit.v3.assert", false)]
    [InlineData("XUnit.Core", false)]
    [InlineData("nunit.framework", false)]
    [InlineData("TUnit.Core", false)]
    [InlineData("Microsoft.VisualStudio.TestPlatform.TestFramework", false)]
    [InlineData("MSTest.TestFramework", false)]
    [InlineData("My.xunit", true)]
    [InlineData("My.nunit", true)]
    [InlineData("My.TUnit", true)]
    [InlineData("My.MSTest", true)]
    [InlineData("Microsoft.VisualStudio", true)]
    public void A_project_that_uses_a_test_framework_is_no_part_of_the_design(string library, bool counts)
    {
        EmitUser("Core");
        EmitUser(library);
        EmitUser("Helper", library);
        WriteProjects("Tests", "Core", "Helper");

        AssemblyModel model = AssemblyModel.Read(Dll("Core"), [Dll("Tests")]);

        Assert.Equal(counts ? "Helper" : "", Names(model.Siblings));
    }

    [Fact]
    public void The_first_file_of_an_assembly_counts_and_only_dll_files_do()
    {
        EmitUser("Core");
        Emit("Twice", "public class Second { }", file: "b.dll");
        Emit("Twice", "public class First { }", file: "a.dll");
        Emit("Twice", "public class Third { }", file: "c.dll");
        Emit("Other", "public class Exe { }", file: "Other.exe");
        File.WriteAllText(Dll("native"), "no assembly");
        WriteProjects("Tests", "Core", "Twice", "Other", "native");

        AssemblyModel model = AssemblyModel.Read(Dll("Core"), [Dll("Tests")]);

        Assert.Equal("Twice", Names(model.Siblings));
        Assert.Equal("First", model.Siblings[0].Types.Last().Name);
    }

    [Fact]
    public void The_files_are_free_once_they_are_read()
    {
        EmitUser("Core");
        EmitUser("Side");
        WriteProjects("Tests", "Core", "Side");
        AssemblyModel model = AssemblyModel.Read(Dll("Core"), [Dll("Tests")]);

        // A build can replace them while the mutants are made: Cecil reads a method's code only when asked.
        File.WriteAllBytes(Dll("Core"), []);
        File.WriteAllBytes(Dll("Side"), []);

        Assert.NotEmpty(Assert.Single(model.Siblings).Types.Last().Methods.Single().Body.Instructions);
        Assert.NotEmpty(model.Types[0].Methods.Single().Body.Instructions);
    }
}

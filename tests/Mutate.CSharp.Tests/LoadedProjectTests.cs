using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MutateNet.Core;
using MutateNet.CSharp.Loading;
using Shouldly;

namespace MutateNet.CSharp.Tests;

/// <summary>What needs no MSBuild load.</summary>
public sealed class LoadedProjectTests
{
    [Theory]
    [InlineData("Shop", "Shop")]
    [InlineData("Shop(net11.0)", "Shop")]
    [InlineData("Shop(old)(net10.0)", "Shop(old)")]
    [InlineData("Shop(beta)", "Shop(beta)")]
    [InlineData("Shop(net11.0", "Shop(net11.0")]
    [InlineData("Shop net11.0)", "Shop net11.0)")]
    [InlineData("(net11.0)", "(net11.0)")]
    [InlineData("S(net11.0-browser)", "S")]
    [InlineData("Shop(net11.0) more", "Shop(net11.0) more")]
    public void The_name_leaves_out_only_a_target_framework(string workspaceName, string name)
    {
        using var workspace = new AdhocWorkspace();
        ProjectLoader.NameOf(workspace.AddProject(workspaceName, LanguageNames.CSharp)).ShouldBe(name);
    }

    [Fact]
    public void One_target_framework_means_no_list_of_them() =>
        new LoadedProject("App", "App.csproj", "App", null, CSharpCompilation.Create("App"), []).TargetFrameworks.ShouldBeEmpty();

    [Fact]
    public async Task Which_framework_to_load_must_be_given()
    {
        ArgumentNullException refused = await Should.ThrowAsync<ArgumentNullException>(() =>
            ProjectLoader.LoadAsync("missing.csproj", null, useCache: false, session: null, selection: null!, TestContext.Current.CancellationToken));
        refused.ParamName.ShouldBe("selection");
    }

    [Theory]
    [InlineData("/a/Gen.One/Type/C.g.cs", "/a/Gen.One/Type/A.g.cs", "/a/Gen.Two/Type/B.g.cs")]
    [InlineData("/a/Gen.Two/Type/B.g.cs", "/a/Gen.One/Type/A.g.cs", "/a/Gen.One/Type/C.g.cs")]
    [InlineData("C:\\x\\Gen.Two\\Type\\B.g.cs", "/z/Gen.One/Type/C.g.cs", "C:\\x\\Gen.One\\Type\\A.g.cs")] // loaded another way
    public void Files_from_generators_come_last_and_always_in_the_same_order(string first, string second, string third)
    {
        string[] generated = [first, second, third];
        CSharpCompilation compilation = TestCompiler.Compile(new[] { generated[0], "src/Z.cs", generated[1], "src/B.cs", generated[2] }.Select(p => ("", p)));

        CSharpCompilation ordered = ProjectLoader.InOneOrder(compilation, generated.ToHashSet());

        ordered.SyntaxTrees.Select(t => t.FilePath.Split('/', '\\')[^1]).ShouldBe(["Z.cs", "B.cs", "A.g.cs", "C.g.cs", "B.g.cs"]);
    }

    [Theory]
    [InlineData("App.AssemblyInfo.cs", true, true)]
    [InlineData(".NETCoreApp,Version=v10.0.AssemblyAttributes.cs", true, true)]
    [InlineData("App.AssemblyInfo.cs", false, false)] // a project without pages in others
    [InlineData("Program.cs", true, false)] // nothing says where the build writes
    public void The_projects_that_bring_pages_along_are_named_as_in_a_build(string sibling, bool written, bool named)
    {
        string folder = Directory.CreateTempSubdirectory("mutate-parts-").FullName;
        try
        {
            string parts = Path.Combine(folder, "App.MvcApplicationPartsAssemblyInfo.cs");
            if (written)
            {
                File.WriteAllText(parts, "[assembly: System.Reflection.AssemblyMetadata(\"part\", \"Pages\")]");
            }

            CSharpCompilation compilation = TestCompiler.Compile([("class P;", "P.cs"), ("", Path.Combine(folder, sibling))]).WithAssemblyName("App");

            CSharpCompilation once = ProjectLoader.WithApplicationParts(compilation);
            CSharpCompilation twice = Should.NotThrow(() => ProjectLoader.WithApplicationParts(once));

            Assert.Multiple(
                () => once.SyntaxTrees.Count(t => t.FilePath == parts).ShouldBe(named ? 1 : 0),
                () => once.Assembly.GetAttributes().Length.ShouldBe(named ? 1 : 0),
                () => twice.ShouldBeSameAs(once));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("A.g.cs")]
    [InlineData("Type/A.g.cs")]
    public void A_generated_file_with_a_short_path_can_be_ordered_too(string path)
    {
        CSharpCompilation ordered = Should.NotThrow(() => ProjectLoader.InOneOrder(TestCompiler.Compile([("", path), ("", "Z.cs")]), new HashSet<string> { path }));

        ordered.SyntaxTrees.Select(t => t.FilePath).ShouldBe(["Z.cs", path]);
    }
}

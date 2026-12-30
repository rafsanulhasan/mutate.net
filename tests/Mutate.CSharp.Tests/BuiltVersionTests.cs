using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;

namespace MutateNet.CSharp.Tests;

/// <summary>The version of the mutated assembly: that of the built one, whatever the design-time build says.</summary>
public sealed class BuiltVersionTests : IDisposable
{
    private const string DesignTime = """
        [assembly: System.Reflection.AssemblyCompanyAttribute("Shop")]
        [assembly: System.Reflection.AssemblyFileVersionAttribute("1.0.0.0")]
        [assembly: System.Reflection.AssemblyInformationalVersionAttribute("1.0.0+abc")]
        [assembly: System.Reflection.AssemblyVersionAttribute("1.0.0.0")]
        """;

    private readonly string _root = Directory.CreateTempSubdirectory("mutate-version-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Build(string attributes)
    {
        string path = Path.Combine(_root, "Shop.dll");
        TestCompiler.Compile(attributes, "Shop.AssemblyInfo.cs").WithAssemblyName("Shop").Emit(path, cancellationToken: TestContext.Current.CancellationToken).Success.ShouldBeTrue();
        return path;
    }

    private static CSharpCompilation Load(string attributes, string file = "Shop.AssemblyInfo.cs") => TestCompiler.Compile(attributes, file).WithAssemblyName("Shop");

    [Fact]
    public void Versions_that_a_package_sets_while_building_are_taken_from_the_built_assembly()
    {
        string built = Build(DesignTime.Replace("1.0.0.0", "8.7.0.0", StringComparison.Ordinal).Replace("1.0.0+abc", "8.7.0-alpha.1", StringComparison.Ordinal));

        CSharpCompilation result = BuiltVersion.Apply(Load(DesignTime), built);

        Assert.Multiple(
            () => result.Assembly.Identity.Version.ShouldBe(new Version(8, 7, 0, 0)),
            () => result.Assembly.GetAttributes().Select(a => $"{a.AttributeClass!.Name} {a.ConstructorArguments[0].Value}").Order(StringComparer.Ordinal).ShouldBe(
            [
                "AssemblyCompanyAttribute Shop", "AssemblyFileVersionAttribute 8.7.0.0", "AssemblyInformationalVersionAttribute 8.7.0-alpha.1", "AssemblyVersionAttribute 8.7.0.0",
            ]));
    }

    [Fact]
    public void Nothing_changes_for_equal_versions_without_a_built_assembly_or_in_code_that_the_user_wrote()
    {
        CSharpCompilation loaded = Load(DesignTime), own = Load(DesignTime, "Properties/Versions.cs");
        string built = Build(DesignTime);

        BuiltVersion.Apply(loaded, built).ShouldBeSameAs(loaded);
        BuiltVersion.Apply(loaded, null).ShouldBeSameAs(loaded);
        BuiltVersion.Apply(loaded, Path.Combine(_root, "none.dll")).ShouldBeSameAs(loaded);
        BuiltVersion.Apply(own, Build("[assembly: System.Reflection.AssemblyVersion(\"2.0.0.0\")]")).ShouldBeSameAs(own);
    }

    [Fact]
    public void A_built_assembly_without_the_other_versions_changes_only_its_own() =>
        BuiltVersion.Apply(Load(DesignTime), Build("[assembly: System.Reflection.AssemblyVersion(\"2.0.0.0\")]"))
            .Assembly.GetAttributes().Select(a => a.ConstructorArguments[0].Value).ShouldBe(["Shop", "1.0.0.0", "1.0.0+abc", "2.0.0.0"]);
}

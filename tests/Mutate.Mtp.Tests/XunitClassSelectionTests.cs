using Mono.Cecil;

namespace MutateNet.Mtp.Tests;

public sealed class XunitClassSelectionTests : IDisposable
{
    // As in xUnit v3, with what the discoverer asks of the test assembly and nothing else.
    private const string Xunit = """
        namespace Xunit.v3
        {
            public class XunitTestFrameworkDiscoverer
            {
                private readonly System.Reflection.Assembly _assembly;
                public XunitTestFrameworkDiscoverer(System.Reflection.Assembly assembly) { _assembly = assembly; }
                protected virtual System.Type[] GetExportedTypes() => _assembly.GetExportedTypes();
                public static string Names() =>
                    string.Join(",", System.Array.ConvertAll(new XunitTestFrameworkDiscoverer(typeof(Shop.A).Assembly).GetExportedTypes(), t => t.FullName));
            }
        }

        namespace Shop
        {
            public class A { }
            public class B { public class Inner { } }
        }
        """;

    private const string Discoverer = "Xunit.v3.XunitTestFrameworkDiscoverer";
    private const string Every = "Shop.A,Shop.B,Shop.B+Inner," + Discoverer;

    private readonly string _root = Directory.CreateTempSubdirectory("mutate-classes-").FullName;

    private string Library => Path.Combine(_root, "xunit.v3.core.dll");

    private string Classes => XunitClassSelection.FileFor(Path.Combine(_root, "page.ctl"));

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(XunitClassSelection.EnvironmentVariable, null);
        Directory.Delete(_root, recursive: true);
    }

    private string Names() => StandIns.Call(Library, Discoverer, ("Names", []))[0];

    [Fact]
    public void Only_the_classes_in_the_file_are_searched()
    {
        StandIns.Compile(Library, Xunit);
        Assert.True(XunitClassSelection.Enable(_root));

        Assert.Equal(Every, Names());
        Environment.SetEnvironmentVariable(XunitClassSelection.EnvironmentVariable, Classes);
        Assert.Equal(Every, Names());
        File.WriteAllText(Classes, "");
        Assert.Equal(Every, Names());
        File.WriteAllText(Classes, "Shop.B+Inner");
        Assert.Equal("Shop.B+Inner", Names());
        File.WriteAllText(Classes, "Shop.A\nShop.B");
        Assert.Equal("Shop.A,Shop.B", Names());
        // A name that is not there says that the selection cannot be trusted.
        File.WriteAllText(Classes, "Shop.A\nShop.Gone");
        Assert.Equal(Every, Names());
    }

    [Fact]
    public void A_library_that_looks_different_stays_as_it_is()
    {
        Assert.False(XunitClassSelection.Enable(_root));

        StandIns.Compile(Library, "namespace Xunit.v3 { public class XunitTestFrameworkDiscoverer { public System.Type[] GetExportedTypes() => null; } }");
        byte[] before = File.ReadAllBytes(Library);
        Assert.False(XunitClassSelection.Enable(_root));
        Assert.Equal(before, File.ReadAllBytes(Library));

        StandIns.Compile(Library, "public class Other { }");
        Assert.False(XunitClassSelection.Enable(_root));
    }

    [Fact]
    public void A_request_names_the_classes_of_its_tests_when_all_are_known()
    {
        var selection = new XunitClassSelection();
        selection.Learn([
            new DiscoveredTest("1", "one", ClassName: "Shop.B"), new DiscoveredTest("2", "two", ClassName: "Shop.A"),
            new DiscoveredTest("3", "three", ClassName: "Shop.B"), new DiscoveredTest("4", "four")]);

        Assert.Equal("Shop.A\nShop.B", selection.ClassesOf(["1", "2", "3"]));
        Assert.Equal("Shop.B", selection.ClassesOf(["3"]));
        Assert.Equal("", selection.ClassesOf(["1", "4"]));
        Assert.Equal("", selection.ClassesOf(["1", "unknown"]));

        selection.Forget(["3", "unknown"]);
        Assert.Equal("", selection.ClassesOf(["1", "3"]));
        Assert.Equal("Shop.B", selection.ClassesOf(["1"]));
    }

    [Fact]
    public void The_added_method_does_not_show_among_the_types_of_xUnit()
    {
        StandIns.Compile(Library, Xunit);
        XunitClassSelection.Enable(_root).ShouldBeTrue();

        using ModuleDefinition module = ModuleDefinition.ReadModule(Library);
        TypeDefinition helper = module.GetType("MutateNet.Runtime.SelectedClasses").ShouldNotBeNull();
        MethodDefinition of = helper.Methods.ShouldHaveSingleItem();
        Assert.Multiple(
            () => (helper is { IsNotPublic: true, IsAbstract: true, IsSealed: true, IsClass: true }).ShouldBeTrue(),
            () => (of is { Name: "Of", IsPublic: true, IsStatic: true, Body.InitLocals: true }).ShouldBeTrue());
    }
}

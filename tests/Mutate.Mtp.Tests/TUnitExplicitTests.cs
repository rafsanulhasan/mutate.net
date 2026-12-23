namespace MutateNet.Mtp.Tests;

public sealed class TUnitExplicitTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-explicit-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Library(string name) => Path.Combine(_root, name + ".dll");

    private void CompileTUnit() => StandIns.Compile(Library("TUnit.Core"), """
        namespace TUnit.Core
        {
            public class TestAttribute : System.Attribute { }
            public class ExplicitAttribute : System.Attribute { }
        }
        """, runtimeCore: true);

    private void Compile(string name, string source, params string[] references) =>
        StandIns.Compile(Library(name), "using TUnit.Core;\n" + source, runtimeCore: true, references: [.. references.Prepend("TUnit.Core").Select(Library)]);

    private const string Tests = """
        namespace Shop
        {
            public class Cart
            {
                [Test] public void Adds() { }
                [Test, Explicit] public void Slow() { }
                [Test] public void Rows(int a) { }
                [Test, Explicit] public void Rows(int a, string b) { }
                [Test, Explicit] public void Both(int a) { }
                [Test, Explicit] public void Both() { }
                public class Inner { [Test, Explicit] public void Slow() { } [Test] public void Adds() { } }
            }

            [Explicit] public class Manual { [Test] public void Runs() { } }
            public class Derived : Manual { [Test] public void Also() { } }
            public class Base { [Test, Explicit] public virtual void Slow() { } }
            public class Overrides : Base { [Test] public override void Slow() { } [Test] public void Adds() { } }
        }
        """;

    private static DiscoveredTest Test(string? type, string? method, string? signature = null) =>
        new($"{type}|{method}|{signature}", "test", ClassName: type, MethodName: method) { MethodSignature = signature };

    private string[] Excluded(params DiscoveredTest[] tests) =>
        [.. tests.Except(TUnitExplicit.Exclude(Library("Shop.Tests"), tests)).Select(t => t.Id)];

    [Fact]
    public void Explicit_methods_and_classes_are_left_out()
    {
        CompileTUnit();
        Compile("Shop.Tests", Tests);

        Assert.Equal(
            ["Shop.Cart|Slow|", "Shop.Cart|Rows|Rows(System.Int32,System.String)", "Shop.Cart|Both|", "Shop.Cart+Inner|Slow|", "Shop.Manual|Runs|", "Shop.Derived|Also|", "Shop.Overrides|Slow|"],
            Excluded(
                Test("Shop.Cart", "Adds"),
                Test("Shop.Cart", "Slow"),
                Test("Shop.Cart", "Rows", "Rows(System.Int32)"),
                Test("Shop.Cart", "Rows", "Rows(System.Int32,System.String)"),
                // Which one is not known: not both are explicit.
                Test("Shop.Cart", "Rows"),
                Test("Shop.Cart", "Both"),
                Test("Shop.Cart", "Missing"),
                Test("Shop.Cart+Inner", "Slow"),
                Test("Shop.Cart+Inner", "Adds"),
                Test("Shop.Manual", "Runs"),
                Test("Shop.Derived", "Also"),
                Test("Shop.Overrides", "Slow"),
                Test("Shop.Overrides", "Adds"),
                Test("Shop.Missing", "Slow"),
                Test(null, "Slow"),
                Test("Shop.Cart", null)));
    }

    [Fact]
    public void An_overload_without_parameters_is_told_apart_by_its_bare_name()
    {
        CompileTUnit();
        Compile("Shop.Tests", "public class Cart { [Explicit] public void Rows() { } public void Rows(int a) { } }");

        Assert.Equal(["Cart|Rows|Rows"], Excluded(Test("Cart", "Rows", "Rows"), Test("Cart", "Rows", "Rows(System.Int32)")));
    }

    [Fact]
    public void Test_libraries_the_project_references_count_too()
    {
        CompileTUnit();
        Compile("Shop.Shared", "namespace Shared { public class Cart { [Explicit] public void Slow() { } } public class Own { [Explicit] public void Slow() { } } public class Twice { [Explicit] public void Slow() { } } }");
        // These have the attribute's name only by chance, or are no test library.
        StandIns.Compile(Library("Shop.Plain"), "namespace Plain { public class Cart { public void Slow() { } } } namespace Shared { public class Twice { public void Slow() { } } }", runtimeCore: true);
        Compile("TUnit.Extra", "namespace Extra { public class Cart { [Explicit] public void Slow() { } } }");
        Compile("Shop.Gone", "namespace Gone { public class Cart { [Explicit] public void Slow() { } } }");
        Compile("Shop.Tests", """
            namespace Shared { public class Own { public void Slow() { } } }
            public class Uses { Plain.Cart b; Shared.Cart a; Extra.Cart c; Gone.Cart d; }
            public class OnGone : Gone.Cart { public void Adds() { } }
            """, "Shop.Shared", "Shop.Plain", "TUnit.Extra", "Shop.Gone");
        File.Delete(Library("Shop.Gone"));

        // A class of the project itself comes before one of a library, and one that holds no tests does not count.
        Assert.Equal(["Shared.Twice|Slow|", "Shared.Cart|Slow|"], Excluded(
            Test("Shared.Own", "Slow"), Test("Shared.Twice", "Slow"),
            Test("Shared.Cart", "Slow"), Test("Plain.Cart", "Slow"), Test("Extra.Cart", "Slow"), Test("Gone.Cart", "Slow"), Test("OnGone", "Adds"), Test("Uses", "Slow")));
    }

    [Fact]
    public void All_tests_stay_when_there_is_nothing_to_read()
    {
        DiscoveredTest[] tests = [Test("Shop.Cart", "Slow")];
        string application = Path.Combine(_root, "Shop.Tests.exe");

        Assert.Same(tests, TUnitExplicit.Exclude(application, tests));
        CompileTUnit();
        Assert.Same(tests, TUnitExplicit.Exclude(application, tests));
        Compile("Shop.Tests", Tests);
        Assert.Empty(TUnitExplicit.Exclude(application, tests));
        File.Delete(Library("TUnit.Core"));
        Assert.Same(tests, TUnitExplicit.Exclude(application, tests));
        CompileTUnit();
        File.WriteAllText(Library("Shop.Tests"), "not an assembly");
        Assert.Same(tests, TUnitExplicit.Exclude(application, tests));
    }
}

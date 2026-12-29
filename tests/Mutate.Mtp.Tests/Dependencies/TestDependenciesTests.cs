using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using MutateNet.Mtp.Dependencies;

namespace MutateNet.Mtp.Tests.Dependencies;

/// <summary>Which edits change the fingerprint of which test, on a small application compiled in memory.</summary>
public sealed class TestDependenciesTests : IDisposable
{
    private const string Source = """
        using System;
        using System.Linq;
        namespace Shop;

        public interface IRate { int Of(int amount); }
        public class LowRate : IRate { public virtual int Of(int amount) => amount / 10; }
        public class HighRate : IRate { public int Of(int amount) => amount / 5; }
        public static class Sums
        {
            public static int Add(int a, int b) => Helper.Same(a) + b;
            public static int[] Doubled(int[] all) => all.Select(x => x * 2).ToArray();
            public static int Alone(int a) => a - 1;
        }
        public static class Helper { public static int Same(int a) => Farther.Same(a); }
        public static class Farther { public static int Same(int a) => a; }
        public class Hidden { public int Secret() => 42; }
        public record Price(int Amount);

        public class AddTests { public void Adds() { if (Sums.Add(2, 3) != 5) throw new Exception("sum"); } }
        public class DoubleTests { public void Doubles() { if (Sums.Doubled(new[] { 2 })[0] != 4) throw new Exception(); } }
        public class RateTests { private readonly IRate _rate = new LowRate(); public void Rates() { if (_rate.Of(10) != 1) throw new Exception(); } }
        public class PriceTests { public void Compares() { if (!new Price(1).Equals(new Price(1))) throw new Exception(); } }
        """;

    private static readonly string[] s_tests = ["Shop.AddTests", "Shop.DoubleTests", "Shop.RateTests", "Shop.PriceTests"];

    private readonly string _root = Directory.CreateTempSubdirectory("mutate-dependencies-").FullName;
    private string? _files = "files";

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Build(string source, string dependencies = """{ "libraries": { "Shop/1.0.0": { "type": "project" } }, "targets": { "net11.0": { "Shop/1.0.0": { "runtime": { "Shop.dll": {} } } } } }""")
    {
        string directory = Directory.CreateDirectory(Path.Combine(_root, Guid.NewGuid().ToString("N"))).FullName;
        MetadataReference[] references = [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal)).Select(p => MetadataReference.CreateFromFile(p))];
        var compilation = CSharpCompilation.Create("Shop", [CSharpSyntaxTree.ParseText(source, path: Path.Combine(directory, "Shop.cs"), encoding: System.Text.Encoding.UTF8, cancellationToken: TestContext.Current.CancellationToken)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug));
        string path = Path.Combine(directory, "Shop.dll");
        EmitResult result;
        using (FileStream assembly = File.Create(path), symbols = File.Create(Path.ChangeExtension(path, ".pdb")))
        {
            result = compilation.Emit(assembly, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb), cancellationToken: TestContext.Current.CancellationToken);
        }

        result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
        File.WriteAllText(Path.Combine(directory, "Shop.deps.json"), dependencies);
        return path;
    }

    private IReadOnlyList<string?> Of(string source, params string[] tests)
    {
        string application = Build(source);
        return Read(application, tests.Length > 0 ? tests : s_tests);
    }

    private IReadOnlyList<string?> Read(string application, string[] tests, Func<int, IEnumerable<string>>? files = null, string[]? staticFiles = null)
    {
        TestDependencies dependencies = TestDependencies.Load(application, _root, () => _files).ShouldNotBeNull();
        return dependencies.Fingerprints([.. tests.Select(Name)], [.. tests.Select(Name)], files ?? (_ => []), staticFiles ?? []);
    }

    // "Shop.AddTests" is a class, "Shop.AddTests.Adds()" a test in it.
    private static TestName Name(string test) =>
        test.EndsWith("()", StringComparison.Ordinal) && test.LastIndexOf('.') is var dot ? new(test[..dot], test[(dot + 1)..^2]) : new(test, null);

    private string[] Changed(string edited)
    {
        IReadOnlyList<string?> before = Of(Source), after = Of(edited);
        before.ShouldAllBe(f => f != null);
        return [.. s_tests.Where((_, i) => before[i] != after[i]).Select(t => t["Shop.".Length..])];
    }

    [Theory]
    [InlineData("a helper's helper", "Same(int a) => a;", "Same(int a) => Math.Max(a, a);", "AddTests")]
    [InlineData("the code itself", "x * 2", "x * 3", "DoubleTests")]
    [InlineData("the test", "\"sum\"", "\"other\"", "AddTests")]
    [InlineData("a class behind an interface", "amount / 10", "amount / 11", "RateTests")]
    [InlineData("a member that a library calls", "record Price(int Amount);", "record Price(int Amount) { public override int GetHashCode() => 1; }", "PriceTests")]
    [InlineData("code that no test uses", "a - 1", "a - 2", "")]
    [InlineData("a comment", "namespace Shop;", "namespace Shop; // sums\n\n", "")]
    [InlineData("a method before one with a lambda", "public static int Alone", "public static int Other(int a) => a; public static int Alone", "")]
    public void Only_tests_that_reach_an_edit_get_another_fingerprint(string what, string old, string @new, string tests)
    {
        Source.ShouldContain(old);

        Changed(Source.Replace(old, @new, StringComparison.Ordinal)).ShouldBe(tests.Length == 0 ? [] : [tests], what);
    }

    [Fact]
    public void A_type_that_no_test_names_counts_for_all_of_them() =>
        Changed(Source.Replace("=> 42", "=> 43", StringComparison.Ordinal)).ShouldBe(["AddTests", "DoubleTests", "RateTests", "PriceTests"]);

    [Fact]
    public void Reflection_makes_all_code_count_for_the_test_that_uses_it()
    {
        string source = Source.Replace("=> Farther.Same(a);", "=> (int)Type.GetType(\"Shop.Sums\")!.GetMethod(\"Alone\")!.Invoke(null, new object[] { a })! + 1;", StringComparison.Ordinal);

        IReadOnlyList<string?> before = Of(source), after = Of(source.Replace("a - 1", "a - 2", StringComparison.Ordinal));

        Assert.Multiple(
            () => after[0].ShouldNotBe(before[0]),
            () => after[1].ShouldBe(before[1]));
    }

    [Fact]
    public void Code_that_reads_a_file_depends_on_every_file()
    {
        string source = Source.Replace("=> Farther.Same(a);", "=> System.IO.File.Exists(\"a\") ? a : a;", StringComparison.Ordinal);
        IReadOnlyList<string?> before = Of(source);

        _files = "other files";
        IReadOnlyList<string?> after = Of(source);
        _files = null;
        IReadOnlyList<string?> unknown = Of(source);

        Assert.Multiple(
            () => after[0].ShouldNotBe(before[0]),
            () => after[1].ShouldBe(before[1]),
            () => unknown[0].ShouldBeNull(),
            () => unknown[1].ShouldBe(before[1]));
    }

    [Theory]
    [InlineData("Environment.GetEnvironmentVariable(\"A\") is null ? a : a")]
    [InlineData("System.Diagnostics.Process.GetCurrentProcess().Id > 0 ? a : a")]
    [InlineData("new System.Net.Http.HttpClient() is null ? a : a")]
    public void Code_that_depends_on_something_outside_has_no_fingerprint(string code)
    {
        IReadOnlyList<string?> found = Of(Source.Replace("=> Farther.Same(a);", $"=> {code};", StringComparison.Ordinal));

        Assert.Multiple(
            () => found[0].ShouldBeNull(),
            () => found[1].ShouldNotBeNull());
    }

    [Fact]
    public void A_file_that_a_test_reached_unseen_counts_for_it()
    {
        string first = Build(Source), second = Build(Source.Replace("a - 1", "a - 2", StringComparison.Ordinal));
        IEnumerable<string> Reached(string application, int test) => test == 1 ? [Path.Combine(Path.GetDirectoryName(application)!, "Shop.cs")] : [];

        IReadOnlyList<string?> before = Read(first, s_tests, i => Reached(first, i)), after = Read(second, s_tests, i => Reached(second, i));

        // It has types that DoubleTests does not name, so they were reached in a way that the graph does not see.
        after[1].ShouldNotBe(before[1]);
        after[0].ShouldBe(before[0]);
        // A file without code of the application: nobody can say what was reached, so all of it counts.
        string[] nowhere = [Path.Combine(_root, "Nowhere.cs")];
        IReadOnlyList<string?> all = Read(first, s_tests, i => i == 1 ? nowhere : []), other = Read(second, s_tests, i => i == 1 ? nowhere : []);
        IReadOnlyList<string?> outside = Read(first, s_tests, staticFiles: nowhere), outsideOther = Read(second, s_tests, staticFiles: nowhere);
        Assert.Multiple(
            () => other[1].ShouldNotBe(all[1]),
            () => other[0].ShouldBe(all[0]),
            () => outsideOther[0].ShouldNotBe(outside[0]));
    }

    [Theory]
    [InlineData("nothing shared", "", "a + 1", "a + 2", "One")]
    [InlineData("a constant", "private const int Size = 1; private static readonly string s_name = \"a\";", "a + 1", "a + 2", "One")]
    [InlineData("a helper of the class", "", "x - 1", "x - 2", "One Two")]
    [InlineData("the body of another test", "", "\"two\"", "\"2\"", "Two")]
    [InlineData("a static field", "private static int s_count;", "a + 1", "a + 2", "One Two")]
    [InlineData("a static list", "private static readonly int[] s_all = { 1 };", "a + 1", "a + 2", "One Two")]
    [InlineData("an object from the framework", "public CodeTests(Hidden shared) { }", "a + 1", "a + 2", "One Two")]
    [InlineData("a source of data", "[SharedDataSource] public int Shared { get; set; }", "a + 1", "a + 2", "One Two")]
    public void The_tests_of_a_class_count_for_each_other_only_when_they_can_share_something(string what, string member, string old, string @new, string tests)
    {
        string source = Source + $$"""
            public static class Code { public static int First(int a) => a + 1; public static int Second(int a) => a * 1; }
            public class SharedDataSourceAttribute : Attribute { }
            public class CodeTests
            {
                {{member}}
                private static int Less(int x) => x - 1;
                public void One() { if (Less(Code.First(1)) != 1) throw new Exception("one"); }
                public void Two() { if (Less(Code.Second(2)) != 1) throw new Exception("two"); }
            }
            """;
        string[] both = ["Shop.CodeTests.One()", "Shop.CodeTests.Two()"];
        source.ShouldContain(old);

        IReadOnlyList<string?> before = Of(source, both), after = Of(source.Replace(old, @new, StringComparison.Ordinal), both);

        before.ShouldAllBe(f => f != null);
        string.Join(' ', new[] { "One", "Two" }.Where((_, i) => before[i] != after[i])).ShouldBe(tests, what);
    }

    [Fact]
    public void A_test_without_a_known_class_depends_on_everything()
    {
        IReadOnlyList<string?> before = Of(Source, "Shop.Nobody"), after = Of(Source.Replace("a - 1", "a - 2", StringComparison.Ordinal), "Shop.Nobody");

        after.Single().ShouldNotBe(before.Single());
    }

    [Fact]
    public void A_file_next_to_the_application_counts_for_every_test_and_a_log_does_not()
    {
        string application = Build(Source), directory = Path.GetDirectoryName(application)!;
        IReadOnlyList<string?> before = Read(application, s_tests);

        File.WriteAllText(Path.Combine(directory, "run.log"), "1");
        IReadOnlyList<string?> withLog = Read(application, s_tests);
        File.WriteAllText(Path.Combine(directory, "appsettings.json"), "{}");
        IReadOnlyList<string?> withSettings = Read(application, s_tests);

        Assert.Multiple(
            () => withLog.ShouldBe(before),
            () => withSettings.Zip(before).ShouldAllBe(p => p.First != p.Second));
    }

    [Fact]
    public void The_whole_application_changes_with_any_of_its_code()
    {
        string Whole(string source) => TestDependencies.Load(Build(source), _root, () => _files).ShouldNotBeNull().Whole;

        Assert.Multiple(
            () => Whole(Source).ShouldBe(Whole(Source)),
            () => Whole(Source.Replace("a - 1", "a - 2", StringComparison.Ordinal)).ShouldNotBe(Whole(Source)));
    }

    [Theory]
    [InlineData("""{ "targets": {} }""")]
    [InlineData("not JSON")]
    public void An_application_whose_parts_cannot_be_told_has_no_fingerprints(string dependencies) =>
        TestDependencies.Load(Build(Source, dependencies), _root, () => _files).ShouldBeNull();

    [Fact]
    public void Without_a_list_of_parts_or_with_a_broken_assembly_there_are_no_fingerprints()
    {
        string bare = Build(Source), broken = Build(Source);
        File.Delete(Path.ChangeExtension(bare, ".deps.json"));
        File.WriteAllText(broken, "no assembly");

        Assert.Multiple(
            () => TestDependencies.Load(bare, _root, () => _files).ShouldBeNull(),
            () => TestDependencies.Load(broken, _root, () => _files).ShouldBeNull(),
            () => Should.Throw<ArgumentNullException>(() => TestDependencies.Load(null!, _root, () => _files)));
    }
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MutateNet.Core;
using MutateNet.CSharp.Il;

namespace MutateNet.CSharp.Tests;

/// <summary>How the IL rewrite maps methods to files, and what it records about each mutant.</summary>
public sealed class IlEngineTests
{
    private static CSharpMutationResult MutateIl(CSharpCompilation compilation, string? directory = null) =>
        TestCompiler.Mutate(compilation, new CSharpMutationOptions { IlMutation = IlMutationMode.All, ProjectDirectory = directory, GeneratorOutput = new HashSet<string>() });

    [Fact]
    public void A_mutant_records_the_statement_it_is_in()
    {
        const string source = "public static class C\n{\n    public static int Add(int a, int b)\n    {\n        return a\n            + b;\n    }\n}\n";

        Mutant mutant = Assert.Single(MutateIl(TestCompiler.Compile(source)).Mutants);

        int start = source.IndexOf("return", StringComparison.Ordinal);
        Assert.Equal(new SourceLocation(5, 9, 6, 17, start, source.IndexOf(';', StringComparison.Ordinal) + 1 - start), mutant.Location);
        Assert.Equal(("+", "-", "il", false, 1), (mutant.OriginalText, mutant.ReplacementText, mutant.Origin, mutant.RunsOncePerProcess, mutant.Id));
        Assert.Equal(MutantStatus.Pending, mutant.Status);
    }

    [Fact]
    public void Ids_follow_file_then_source_order_whatever_the_metadata_order_is()
    {
        CSharpMutationResult result = MutateIl(TestCompiler.Compile(
        [
            ("public class Z { public int N; public int A(int a) => a + 1; public System.Func<int, int> B() => x => N + x - 2; public int C(int a) => a * 3; }", "src/Z.cs"),
            ("public class A { public int B(int a) => a / 4; }", "src/A.cs"),
        ]));

        Assert.Equal(
            ["1 src/A.cs 4", "2 src/A.cs /", "3 src/Z.cs 1", "4 src/Z.cs +", "5 src/Z.cs +", "6 src/Z.cs 2", "7 src/Z.cs -", "8 src/Z.cs 3", "9 src/Z.cs *"],
            result.Mutants.Select(m => $"{m.Id} {m.FilePath} {m.OriginalText}"));
    }

    [Theory]
    [InlineData("static C() { N = 5; }", true)]
    [InlineData("public C() { N = 5; }", false)]
    [InlineData("[System.Runtime.CompilerServices.ModuleInitializer] internal static void Start() { N = 5; }", true)]
    [InlineData("[System.Obsolete] internal static void Start() { N = 5; }", false)]
    public void Static_constructors_and_module_initializers_run_once_per_process(string member, bool once)
    {
        CSharpMutationResult result = MutateIl(TestCompiler.Compile("public class C { public static int N; " + member + " }"));

        Assert.Equal(once, Assert.Single(result.Mutants).RunsOncePerProcess);
    }

    [Fact]
    public void Keys_stay_when_other_methods_change_and_change_with_the_method()
    {
        string[] Keys(string source) => [.. MutateIl(TestCompiler.Compile(source)).Mutants
            .Where(m => m.OriginalText is "+" or "*").Select(m => m.Key.ToString())];
        const string source = "public static class C { public static string A(int a) => a + 1 + \"x\"; public static int B(int a) => a * 2; }";
        string[] keys = Keys(source);

        Assert.Equal(2, keys.Distinct().Count());
        Assert.Equal(keys, Keys(source.Replace("a + 1", "a   +   1", StringComparison.Ordinal)));
        foreach (string change in new[] { "a + 2 + \"x\"", "a + 1 + \"y\"", "a + 1 + a + \"x\"" })
        {
            string[] changed = Keys(source.Replace("a + 1 + \"x\"", change, StringComparison.Ordinal));
            Assert.NotEqual(keys[0], changed[0]);
            Assert.Equal(keys[1], changed[^1]);
        }

        // A branch to another place and another call are other bodies too.
        Assert.NotEqual(Keys("static class C { static int A(bool b, int a) { if (b) { a += 7; } return a; } }")[0], Keys("static class C { static int A(bool b, int a) { a += 7; if (b) { } return a; } }")[0]);
        Assert.NotEqual(Keys("static class C { static int A(int a) => a + A(1); static int B(int a) => a; }")[0], Keys("static class C { static int A(int a) => a + B(1); static int B(int a) => a; }")[0]);
        Assert.NotEqual(
            Keys("static class C { static int A(int a) { switch (a) { case 0: a += 1; break; case 1: break; case 2: a += 1; break; } return a; } }")[0],
            Keys("static class C { static int A(int a) { switch (a) { case 0: break; case 1: a += 1; break; case 2: a += 1; break; } return a; } }")[0]);
    }

    [Fact]
    public void File_local_types_keep_their_keys_wherever_the_file_is()
    {
        const string source = "file static class C { public static int Add(int a, int b) { System.Func<int, int> f = x => x + b; return f(a); } }";
        string Key(string path) => Assert.Single(TestCompiler.Mutate(TestCompiler.Compile(source, path), new CSharpMutationOptions
        {
            IlMutation = IlMutationMode.All,
            GeneratorOutput = new HashSet<string> { path },
        }).Mutants).Key.ToString();

        Assert.Equal(Key("one/Gen/Type/C.g.cs"), Key("another/Gen/Type/C.g.cs"));
        Assert.NotEqual(Key("one/Gen/Type/C.g.cs"), Key("one/Gen/Type/D.g.cs"));
    }

    [Theory]
    [InlineData("/_/src/C.cs", true)] // a path map
    [InlineData("C:\\_\\src\\C.cs", true)]
    [InlineData("C.cs", true)]
    [InlineData("src/D.cs", false)]
    public void A_method_is_found_by_the_end_of_a_mapped_path(string recorded, bool found)
    {
        CSharpMutationResult placed = MutationEngine.Mutate(
            TestCompiler.Compile("public static class C { public static int Add(int a, int b) => a + b; }", recorded),
            new CSharpMutationOptions { Filter = new MutationFilter { ExcludeMutators = ["*"] } },
            cancellationToken: TestContext.Current.CancellationToken);
        using var pe = new MemoryStream();
        using var pdb = new MemoryStream();
        Assert.True(MutationEngine.Emit(placed, pe, pdb, TestContext.Current.CancellationToken).Success);
        SyntaxTree Tree(string path) => CSharpSyntaxTree.ParseText("public static class C { public static int Add(int a, int b) => a + b; }", path: path, cancellationToken: TestContext.Current.CancellationToken);

        IlRewriteResult result = IlMutationEngine.Rewrite(
            pe.ToArray(),
            pdb.ToArray(),
            new IlRewriteRequest
            {
                Mode = IlMutationMode.All,
                FirstId = 9,
                Trees = new Dictionary<string, SyntaxTree> { ["src/C.cs"] = Tree("src/C.cs"), ["other/B.cs"] = Tree("other/B.cs") },
                IsGenerated = _ => true,
                IsIncluded = (_, _) => true,
                ReportPath = tree => "report/" + tree.FilePath,
                Enabled = _ => true,
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(found ? ["9 report/src/C.cs"] : [], result.Mutants.Select(m => $"{m.Id} {m.FilePath}"));
        Assert.Equal(found ? ["report/src/C.cs"] : [], result.SourceTexts.Keys);
        Assert.Empty(result.Warnings);
        Assert.Equal("MZ"u8, result.Assembly.AsSpan(0, 2));
        Assert.Equal("BSJB"u8, result.Pdb.AsSpan(0, 4));
    }

    [Fact]
    public void A_strong_named_assembly_is_mutated_with_a_warning()
    {
        CSharpCompilation compilation = TestCompiler.Compile("public static class C { public static int Add(int a, int b) => a + b; }").WithAssemblyName("Signed");
        // The public key of any strong name; public signing needs no private key.
        byte[] key = typeof(Xunit.Assert).Assembly.GetName().GetPublicKey() is { Length: > 0 } own ? own : typeof(Uri).Assembly.GetName().GetPublicKey()!;
        compilation = compilation.WithOptions(compilation.Options.WithCryptoPublicKey([.. key]).WithPublicSign(true));

        CSharpMutationResult result = MutateIl(compilation);

        Assert.Single(result.Mutants);
        Assert.Equal(
            "Signed is strong-named: the IL-mutated assembly keeps its public key but is not re-signed. .NET (Core) and full-trust .NET Framework do not check the signature.",
            Assert.Single(result.Warnings));
        CSharpCompilation empty = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(CSharpSyntaxTree.ParseText("public class Empty;", path: "src/Empty.cs", cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(MutateIl(empty).Warnings);
    }

    [Fact]
    public void Without_the_runtime_switch_nothing_is_rewritten()
    {
        using var pe = new MemoryStream();
        using var pdb = new MemoryStream();
        Assert.True(TestCompiler.Compile("public class C;").Emit(pe, pdb, options: new(debugInformationFormat: Microsoft.CodeAnalysis.Emit.DebugInformationFormat.PortablePdb), cancellationToken: TestContext.Current.CancellationToken).Success);

        var exception = Assert.Throws<InvalidOperationException>(() => IlMutationEngine.Rewrite(
            pe.ToArray(),
            pdb.ToArray(),
            new IlRewriteRequest
            {
                Mode = IlMutationMode.All,
                FirstId = 1,
                Trees = new Dictionary<string, SyntaxTree>(),
                IsGenerated = _ => false,
                IsIncluded = (_, _) => true,
                ReportPath = tree => tree.FilePath,
                Enabled = _ => true,
            },
            TestContext.Current.CancellationToken));

        Assert.Equal("MutateNet.Runtime.MutantControl is missing from the mutated assembly.", exception.Message);
    }

    [Fact]
    public void Files_outside_the_project_and_excluded_files_keep_their_code()
    {
        string root = Path.Combine(Path.GetTempPath(), "mutate-il-files", "App");
        const string source = "public static class {0} { public static int Add(int a, int b) => a + b; }";
        CSharpCompilation compilation = TestCompiler.Compile(new[] { Path.Combine(root, "A.cs"), Path.Combine(root, "..", "B.cs"), Path.Combine(root, "C.cs") }
            .Select(p => (source.Replace("{0}", Path.GetFileNameWithoutExtension(p), StringComparison.Ordinal), p)));

        CSharpMutationResult result = TestCompiler.Mutate(compilation, new CSharpMutationOptions
        {
            IlMutation = IlMutationMode.All,
            ProjectDirectory = root,
            GeneratorOutput = new HashSet<string>(),
            Filter = new MutationFilter { ExcludeFiles = ["C.cs"] },
        });

        Assert.Equal(["A.cs"], result.Mutants.Select(m => m.FilePath));
        Assert.Empty(result.SourceTexts); // hand-written: the reports read the file itself
    }
}

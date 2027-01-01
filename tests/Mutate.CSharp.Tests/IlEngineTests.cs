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

    private const string Adder = "public static class C { public static int Add(int a, int b) => a + b; }";

    private static SyntaxTree Tree(string path, string source = Adder) =>
        CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview), path, System.Text.Encoding.UTF8, TestContext.Current.CancellationToken);

    /// <summary>Rewrites the compilation's assembly, which has the runtime switch but no mutant, as if the project had the given trees.</summary>
    private static (IlRewriteResult Result, byte[] Original) Rewrite(CSharpCompilation compilation, IEnumerable<SyntaxTree> trees, CancellationToken? cancellation = null, bool generated = true, IReadOnlyList<string>? references = null)
    {
        CSharpMutationResult placed = MutationEngine.Mutate(
            compilation, new CSharpMutationOptions { Filter = new MutationFilter { ExcludeMutators = ["*"] } }, cancellationToken: TestContext.Current.CancellationToken);
        using var pe = new MemoryStream();
        using var pdb = new MemoryStream();
        Assert.True(MutationEngine.Emit(placed, pe, pdb, TestContext.Current.CancellationToken).Success);
        return (IlMutationEngine.Rewrite(
            pe.ToArray(),
            pdb.ToArray(),
            new IlRewriteRequest
            {
                Mode = IlMutationMode.All,
                FirstId = 9,
                Trees = trees.ToDictionary(t => t.FilePath),
                IsGenerated = _ => generated,
                IsIncluded = (_, _) => true,
                ReportPath = tree => "report/" + tree.FilePath,
                Enabled = _ => true,
                ReferenceDirectories = references ?? [],
            },
            cancellation ?? TestContext.Current.CancellationToken), pe.ToArray());
    }

    [Theory]
    [InlineData("/_/src/C.cs", "src/C.cs")] // a path map
    [InlineData("C:\\_\\src\\C.cs", "src/C.cs")]
    [InlineData("src\\C.cs", "src/C.cs")]
    [InlineData("C.cs", "src/C.cs")]
    [InlineData("src/D.cs", null)]
    [InlineData("/_/NotC.cs", null)]
    [InlineData("tC.cs", null)]
    [InlineData("/_/NotB.cs", null)]
    [InlineData("other/B.cs", "other/B.cs")]
    [InlineData("B.cs", "B.cs")] // the very path, though another ends with it
    [InlineData("/_/x/other/B.cs", "other/B.cs")] // the longest end
    [InlineData("/_/root/R.cs", "/root/R.cs")]
    [InlineData("root/R.cs", "/root/R.cs")]
    [InlineData("win/W.cs", "C:\\win\\W.cs")]
    public void A_method_is_found_by_the_end_of_a_mapped_path(string recorded, string? found)
    {
        (IlRewriteResult result, _) = Rewrite(
            TestCompiler.Compile(Adder, recorded), new[] { "B.cs", "src/C.cs", "other/B.cs", "/root/R.cs", "C:\\win\\W.cs" }.Select(p => Tree(p)));

        Assert.Equal(found is null ? [] : [$"9 report/{found}"], result.Mutants.Select(m => $"{m.Id} {m.FilePath}"));
        Assert.Equal(found is null ? [] : ["report/" + found], result.SourceTexts.Keys);
        Assert.Empty(result.Warnings);
        Assert.Equal("MZ"u8, result.Assembly.AsSpan(0, 2));
        Assert.Equal("BSJB"u8, result.Pdb.AsSpan(0, 4));
    }

    [Fact]
    public void The_runtime_switch_itself_is_never_mutated()
    {
        string[] paths = [];
        CSharpMutationResult placed = MutationEngine.Mutate(TestCompiler.Compile("public class C;"), new CSharpMutationOptions(), cancellationToken: TestContext.Current.CancellationToken);
        paths = [.. placed.Compilation.SyntaxTrees.Select(t => t.FilePath)];

        (IlRewriteResult result, _) = Rewrite(TestCompiler.Compile(Adder), paths.Append("src/Sample.cs").Distinct().Select(p => Tree(p)));

        Assert.True(paths.Length > 1);
        Assert.Equal(["report/src/Sample.cs"], result.Mutants.Select(m => m.FilePath));
    }

    [Fact]
    public void Types_of_every_namespace_are_mutated()
    {
        const string Types = """
            public static class First { public static int Add(int a, int b) => a + b; }
            namespace Apple { public static class Second { public static int Add(int a, int b) => a + b; } }
            namespace MutateNet.Runtime.More { public static class Third { public static int Add(int a, int b) => a + b; } }
            namespace Zebra { public static class Fourth { public static int Add(int a, int b) => a + b; } }
            """;

        (IlRewriteResult result, _) = Rewrite(TestCompiler.Compile(Types), [Tree("src/Sample.cs")]);

        Assert.Equal([1, 2, 3, 4], result.Mutants.Where(m => m.MutatorId == "il.arith.add-to-sub").Select(m => m.Location.StartLine));
    }

    [Fact]
    public void A_cancelled_rewrite_stops() => Assert.Throws<OperationCanceledException>(
        () => Rewrite(TestCompiler.Compile("public class C;"), [], new CancellationToken(canceled: true), generated: false));

    [Fact]
    public void Line_directives_decide_which_file_a_method_is_in()
    {
        const string source = """
            public static class C
            {
            #line hidden
                public static int Hidden(int a) => a + 1;
            #line 500 "src/C.cs"
                public static int Far(int a) => a * 2;
            #line 3 "Page.razor"
                public static int Elsewhere(int a) => a / 3;
            #line 2 "src/C.cs"
                public static int Both(int a)
                {
                    a -= 4;
            #line 9 "src/D.cs"
                    return a % 5;
                }
            }
            """;

        (IlRewriteResult result, _) = Rewrite(TestCompiler.Compile(source.ReplaceLineEndings("\n"), "src/C.cs"), [Tree("src/C.cs", "// one line"), Tree("src/D.cs")]);

        Assert.Equal(
            [
                "% report/src/D.cs (9,9)-(9,22) 0 0",
                "* report/src/C.cs (500,37)-(500,42) 0 0",
                "- report/src/C.cs (4,9)-(4,16) 0 0",
                "2 report/src/C.cs (500,37)-(500,42) 0 0",
                "4 report/src/C.cs (4,9)-(4,16) 0 0",
                "5 report/src/D.cs (9,9)-(9,22) 0 0",
            ],
            result.Mutants.Select(m => $"{m.OriginalText} {m.FilePath} ({m.Location.StartLine},{m.Location.StartColumn})-({m.Location.EndLine},{m.Location.EndColumn}) {m.Location.SpanStart} {m.Location.SpanLength}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public void References_are_read_from_the_folders_the_compiler_took_them_from()
    {
        string folder = Directory.CreateTempSubdirectory("mutate-il-reference-").FullName;
        try
        {
            // The value of an attribute's enum argument can only be read with the enum's definition.
            string library = Path.Combine(folder, "Kinds.dll");
            CSharpCompilation kinds = TestCompiler.Compile("public enum Kind : long { One, Two } public class KindAttribute(Kind kind) : System.Attribute { public Kind Value => kind; }").WithAssemblyName("Kinds");
            Assert.True(kinds.Emit(library, cancellationToken: TestContext.Current.CancellationToken).Success);
            CSharpCompilation compilation = TestCompiler.Compile(Adder)
                .AddReferences(MetadataReference.CreateFromFile(library));
            compilation = compilation.ReplaceSyntaxTree(compilation.SyntaxTrees[0], Tree("src/Sample.cs", Adder.Replace("public static int", "[Kind(Kind.Two)] public static int", StringComparison.Ordinal)));

            CSharpMutationResult result = MutateIl(compilation);

            Assert.Empty(result.Warnings);
            Assert.Equal(["+"], result.Mutants.Select(m => m.OriginalText));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static string[] Code(byte[] assembly, string method)
    {
        using var module = Mono.Cecil.ModuleDefinition.ReadModule(new MemoryStream(assembly));
        return [.. module.GetTypes().SelectMany(t => t.Methods).Single(m => m.FullName.EndsWith(method, StringComparison.Ordinal)).Body.Instructions.Select(i =>
            $"{i.Offset}: {i.OpCode.Name}" + i.Operand switch { null => "", Mono.Cecil.Cil.Instruction target => " " + target.Offset, Mono.Cecil.MethodReference called => " " + called.Name, var other => $" {other}" })];
    }

    [Fact]
    public void Each_mutant_is_behind_the_switch_and_the_code_stays_short()
    {
        const string source = "public static class C { public static bool Less(int a, int b) => a < b; public static bool NotLess(int a, int b) => a >= b; public static int Same(int a) { return a; } }";

        (IlRewriteResult result, byte[] original) = Rewrite(TestCompiler.Compile(source, optimization: OptimizationLevel.Release), [Tree("src/Sample.cs", source)]);

        Assert.Equal(
            [
                "0: ldarg.0",
                "1: ldarg.1",
                "2: ldc.i4.s 9",
                "4: call Is",
                "9: brtrue.s 24",
                "11: ldc.i4.s 10",
                "13: call Is",
                "18: brtrue.s 31",
                "20: clt",
                "22: br.s 36",
                "24: cgt",
                "26: ldc.i4.0",
                "27: ceq",
                "29: br.s 36",
                "31: clt",
                "33: ldc.i4.0",
                "34: ceq",
                "36: ret",
            ],
            Code(result.Assembly, "::Less(System.Int32,System.Int32)"));
        // The comparison and its negation are one site: the instructions after the first stay as nops, which a jump may lead to.
        Assert.Equal(
            [
                "0: ldarg.0",
                "1: ldarg.1",
                "2: ldc.i4.s 11",
                "4: call Is",
                "9: brtrue.s 27",
                "11: ldc.i4.s 12",
                "13: call Is",
                "18: brtrue.s 31",
                "20: clt",
                "22: ldc.i4.0",
                "23: ceq",
                "25: br.s 33",
                "27: cgt",
                "29: br.s 33",
                "31: clt",
                "33: nop",
                "34: nop",
                "35: ret",
            ],
            Code(result.Assembly, "::NotLess(System.Int32,System.Int32)"));
        Assert.Equal(["0: ldarg.0", "1: ret"], Code(result.Assembly, "::Same(System.Int32)"));
        Assert.Equal(["0: ldc.i4.s 12", "2: ret"], Code(result.Assembly, "::get_MutantCount()"));

        Assert.Equal(source.IndexOf("a < b", StringComparison.Ordinal), result.Mutants[0].Location.SpanStart); // on the last line
        using var before = Mono.Cecil.ModuleDefinition.ReadModule(new MemoryStream(original));
        using var after = Mono.Cecil.ModuleDefinition.ReadModule(new MemoryStream(result.Assembly));
        Assert.NotEqual(before.Mvid, after.Mvid);
    }

    [Fact]
    public void Keys_are_the_same_in_every_version()
    {
        // The result cache finds a mutant by its key, so a key that changes throws every saved verdict away.
        const string source = """
            file static class C
            {
                public static string Text(int a) => a switch { 0 => "zero", 1 => "one", 2 => "two", 3 => "three", _ => Other(a + 1L) };
                private static string Other(long a) { while (a > 5) { a /= 2; } return a.ToString(); }
            }
            """;

        CSharpMutationResult result = MutateIl(TestCompiler.Compile(source.ReplaceLineEndings("\n"), optimization: OptimizationLevel.Release));

        Assert.Equal(["6dd90d0390d9a86c30304ba1730181ae", "f0ec8635ec480bccd5e07310b8b8b29d"], result.Mutants.Where(m => m.OriginalText is "+" or "/").Select(m => m.Key.ToString()));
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
        CSharpCompilation empty = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(CSharpSyntaxTree.ParseText("public class Empty;", path: "src/Empty.cs", encoding: System.Text.Encoding.UTF8, cancellationToken: TestContext.Current.CancellationToken));
        CSharpMutationResult none = MutateIl(empty);
        Assert.Empty(none.UnresolvedErrors);
        Assert.Empty(none.Mutants);
        Assert.Empty(none.Warnings);
    }

    [Theory]
    [InlineData("public class C;", "MutateNet.Runtime.MutantControl is missing from the mutated assembly.")]
    [InlineData("namespace MutateNet.Runtime; public static class MutantControl { public static int MutantCount => 1000; }", "Sequence contains no matching element")]
    [InlineData("namespace MutateNet.Runtime; public static class MutantControl { public static bool Is(int id) => false; }", "Sequence contains no matching element")]
    [InlineData("namespace MutateNet.Runtime; public static class MutantControl { public static bool Is(int id) => false; public static int MutantCount { get; } }", "Sequence contains no matching element")]
    public void Without_the_runtime_switch_nothing_is_rewritten(string source, string message)
    {
        using var pe = new MemoryStream();
        using var pdb = new MemoryStream();
        TestCompiler.Compile(source).Emit(pe, pdb, options: new(debugInformationFormat: Microsoft.CodeAnalysis.Emit.DebugInformationFormat.PortablePdb), cancellationToken: TestContext.Current.CancellationToken).Success.ShouldBeTrue();

        var exception = Should.Throw<InvalidOperationException>(() => IlMutationEngine.Rewrite(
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

        exception.Message.ShouldBe(message);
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

    private const string FirstPart = "public static partial class C { public static readonly string One = \"one\"; }";
    private const string SecondPart = "public static partial class C { public static readonly string Two = \"two\"; public static readonly string Three = \"three\"; }";

    [Theory]
    [InlineData(new string[0], new[] { "A.cs \"one\"", "B.cs \"two\"", "B.cs \"three\"" })]
    [InlineData(new[] { "A.cs" }, new[] { "B.cs \"two\"", "B.cs \"three\"" })]
    [InlineData(new[] { "B.cs" }, new[] { "A.cs \"one\"" })]
    [InlineData(new[] { "A.cs", "B.cs" }, new string[0])]
    public void A_static_constructor_is_mutated_for_every_file_its_initializers_are_in(string[] excluded, string[] expected)
    {
        CSharpMutationResult result = TestCompiler.Mutate(TestCompiler.Compile([(FirstPart, "A.cs"), (SecondPart, "B.cs")]), new CSharpMutationOptions
        {
            IlMutation = IlMutationMode.All,
            GeneratorOutput = new HashSet<string>(),
            Filter = new MutationFilter { ExcludeFiles = excluded },
        });

        Assert.Multiple(
            () => result.Mutants.Select(m => $"{m.FilePath} {m.OriginalText}").ShouldBe(expected),
            () => result.Mutants.ShouldAllBe(m => m.RunsOncePerProcess),
            () => result.Mutants.Select(m => m.Id).ShouldBe(Enumerable.Range(1, expected.Length)),
            () => result.Mutants.Select(m => m.Key).Distinct().Count().ShouldBe(expected.Length),
            () => result.UnresolvedErrors.ShouldBeEmpty());
    }

    [Fact]
    public void Mutants_of_one_static_constructor_from_two_files_each_change_their_own_field()
    {
        CSharpMutationResult result = MutateIl(TestCompiler.Compile([(FirstPart, "A.cs"), (SecondPart, "B.cs")]));

        string[] fields = ["One", "Two", "Three"];
        foreach (Mutant mutant in result.Mutants)
        {
            using MutatedAssembly assembly = TestCompiler.Load(result);
            assembly.Activate(mutant.Id);
            string[] empty = [.. fields.Where(f => Equals(assembly.Assembly.GetType("C")!.GetField(f)!.GetValue(null), ""))];
            empty.ShouldBe([fields[mutant.Id - 1]]);
        }
    }

    [Theory]
    [InlineData("object _o; object M() => _o ??= new object();", true)]
    [InlineData("static object _o; static object M() => _o ??= new object();", true)]
    [InlineData("int? _o; int? M() => _o ??= N(); static int N() => default;", true)]
    [InlineData("object _o; object M() { if (_o == null) { _o = new object(); } return _o; }", true)]
    [InlineData("object _o; object M() { if (_o is not null) { return _o; } return _o = new object(); }", true)]
    [InlineData("static bool s_ready; static void M(bool now) { if (!s_ready) { s_ready = now; } }", true)]
    [InlineData("static System.Func<int, int> M() => x => x;", true)] // the compiler keeps the delegate in a field
    [InlineData("object _o; object M() => _o ?? new object();", false)] // never filled here
    [InlineData("object _o; object M(object a) { if (a == null) { _o = a; } return _o; }", false)]
    [InlineData("object _a, _b; object M() { if (_a == null) { _b = _a; } return _b; }", false)]
    public void Only_a_process_that_has_not_filled_a_cache_shows_the_mutants_of_its_check(string members, bool fresh)
    {
        foreach (OptimizationLevel optimization in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            CSharpMutationResult result = MutateIl(TestCompiler.Compile("class C { " + members + " }", optimization: optimization));

            Mutant[] checks = [.. result.Mutants.Where(m => m.MutatorId.StartsWith("il.branch", StringComparison.Ordinal) || m.MutatorId.StartsWith("il.compare", StringComparison.Ordinal))];
            checks.ShouldNotBeEmpty();
            checks.ShouldAllBe(m => m.NeedsFreshHost == fresh, $"{optimization}: {string.Join(", ", checks.Select(c => c.MutatorId))}");
        }
    }

    [Fact]
    public void Locals_of_an_iterator_are_not_a_cache()
    {
        CSharpMutationResult result = MutateIl(TestCompiler.Compile(
            "class C { System.Collections.Generic.IEnumerable<object> M(object a) { object o = null; while (true) { if (o == null) { o = a; } yield return o; } } }"));

        result.Mutants.ShouldContain(m => m.MutatorId.StartsWith("il.branch", StringComparison.Ordinal) || m.MutatorId.StartsWith("il.compare", StringComparison.Ordinal));
        result.Mutants.ShouldAllBe(m => !m.NeedsFreshHost);
    }
}

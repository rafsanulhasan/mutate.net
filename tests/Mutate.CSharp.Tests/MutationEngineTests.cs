using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>What the engine records about each mutant, and how it handles files, ids, options and compile errors.</summary>
public sealed class MutationEngineTests
{
    private static MutationFilter Only(params string[] ids) =>
        new() { ExcludeMutators = [.. MutationEngine.Mutators.Select(m => m.Id).Except(ids, StringComparer.Ordinal)] };

    [Fact]
    public void A_mutant_records_where_it_is_and_what_it_changes()
    {
        const string source = "public static class C\n{\n    public static int Add(int a, int b) =>\n        a\n        + b;\n}\n";

        Mutant mutant = Assert.Single(TestCompiler.Mutate(source).Mutants);

        Assert.Equal(1, mutant.Id);
        Assert.Equal("arith.plus-to-minus", mutant.MutatorId);
        Assert.Equal("+ → -", mutant.Description);
        Assert.Equal("src/Sample.cs", mutant.FilePath);
        Assert.Equal(new SourceLocation(4, 9, 5, 12, source.IndexOf("a\n", StringComparison.Ordinal), 13), mutant.Location);
        Assert.Equal("a\n        + b", mutant.OriginalText);
        Assert.Equal("a - b", mutant.ReplacementText);
        Assert.Equal(MutantStatus.Pending, mutant.Status);
        Assert.Null(mutant.StatusReason);
        Assert.Null(mutant.Origin);
        Assert.False(mutant.RunsOncePerProcess);
    }

    [Fact]
    public void Ids_follow_the_first_id_through_files_in_path_order()
    {
        CSharpCompilation compilation = TestCompiler.Compile(
        [
            ("public static class Z { public static int Sub(int a, int b) => a - b; }", "src/Z.cs"),
            ("public static class A { public static int Add(int a, int b) => a + b + 1; }", "src/A.cs"),
        ]);

        CSharpMutationResult result = TestCompiler.Mutate(compilation, new CSharpMutationOptions { FirstMutantId = 40 });

        Assert.Equal(
            [(40, "src/A.cs", "a + b + 1"), (41, "src/A.cs", "a + b"), (42, "src/Z.cs", "a - b")],
            result.Mutants.Select(m => (m.Id, m.FilePath, m.OriginalText)));
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(42, Assert.IsType<int>(assembly.Assembly.GetType("MutateNet.Runtime.MutantControl")!.GetProperty("MutantCount")!.GetValue(null)));
        Assert.Equal(4, assembly.Call(0, "A", "Add", 1, 2));
        Assert.Equal(2, assembly.Call(40, "A", "Add", 1, 2));
        Assert.Equal(3, assembly.Call(0, "Z", "Sub", 1, -2));
        Assert.Equal(-1, assembly.Call(42, "Z", "Sub", 1, -2));
    }

    [Fact]
    public void Compile_errors_are_rolled_back_with_ids_that_start_above_one()
    {
        CSharpCompilation compilation = TestCompiler.Compile("""
            public static class C
            {
                public static int Pick(bool a)
                {
                    int n;
                    if (a) { n = 1; a = false; } else { n = 2; }
                    return n;
                }
            }
            """);

        CSharpMutationResult result = TestCompiler.Mutate(compilation, new CSharpMutationOptions { FirstMutantId = 100 });

        Assert.Equal(
            [
                "100 block.remove: { int n; if (a) { n = 1; a = false; } else { n = 2; } return n; } => { return default!; }",
                "101 conditional.to-true: a => true",
                "102 conditional.to-false: a => false",
                "103 conditional.negate: a => !(a)",
                "104 block.remove: { n = 1; a = false; } => { } [CS0165]",
                "105 statement.remove-expression: a = false; => { }",
                "106 bool.false-to-true: false => true",
            ],
            result.Mutants.Select(m => $"{m.Id} {MutantList.Line(m)}"));
        Assert.Equal("CS0165: Use of unassigned local variable 'n'", result.Mutants[4].StatusReason);
        Assert.Equal(1, result.RollbackRounds);
        Assert.Empty(result.UnresolvedErrors);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(2, assembly.Call(0, "C", "Pick", false));
        Assert.Equal(1, assembly.Call(101, "C", "Pick", false));
    }

    [Fact]
    public void Without_rollback_rounds_the_errors_stay_and_nothing_is_written()
    {
        CSharpCompilation compilation = TestCompiler.Compile("public static class C { public static int One(bool a) { int n; if (a) { n = 1; a = false; } else { n = 2; } return n; } }");
        CSharpMutationResult result = MutationEngine.Mutate(
            compilation, new CSharpMutationOptions { MaxRollbackRounds = 0 }, cancellationToken: TestContext.Current.CancellationToken);
        using var pe = new MemoryStream();
        using var pdb = new MemoryStream();

        CSharpEmitOutcome outcome = MutationEngine.Emit(result, pe, pdb, TestContext.Current.CancellationToken);

        Assert.False(outcome.Success);
        Assert.NotEmpty(outcome.Errors);
        Assert.All(outcome.Errors, e => Assert.Equal("CS0165", e.Id));
        Assert.Same(outcome.Errors, result.UnresolvedErrors);
        Assert.Equal(0, result.RollbackRounds);
        Assert.Equal(0, pe.Length);
        Assert.Equal(0, pdb.Length);
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.CompileError);
    }

    [Fact]
    public void An_error_of_the_project_itself_belongs_to_no_mutant()
    {
        CSharpCompilation compilation = TestCompiler.Compile("public static class C { public static int Add(int a, int b) => a + b; }")
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText("public class Broken { Missing _m; public int N() => 1 + 2; }", new CSharpParseOptions(LanguageVersion.Preview), "src/Broken.cs", cancellationToken: TestContext.Current.CancellationToken));
        CSharpMutationResult result = MutationEngine.Mutate(compilation, new CSharpMutationOptions(), cancellationToken: TestContext.Current.CancellationToken);

        CSharpEmitOutcome outcome = MutationEngine.Emit(result, new MemoryStream(), null, TestContext.Current.CancellationToken);

        Assert.False(outcome.Success);
        Assert.Equal("CS0246", Assert.Single(outcome.Errors).Id);
        Assert.Equal(outcome.Errors, result.UnresolvedErrors);
        Assert.Equal(0, result.RollbackRounds);
        Assert.All(result.Mutants, m => Assert.Equal(MutantStatus.Pending, m.Status));
    }

    [Fact]
    public void The_symbols_and_the_assembly_are_both_written()
    {
        CSharpMutationResult result = MutationEngine.Mutate(
            TestCompiler.Compile("public static class C { public static int Add(int a, int b) => a + b; }"),
            new CSharpMutationOptions(),
            cancellationToken: TestContext.Current.CancellationToken);
        using var pe = new MemoryStream();
        using var pdb = new MemoryStream();

        Assert.True(MutationEngine.Emit(result, pe, pdb, TestContext.Current.CancellationToken).Success);

        Assert.Equal("MZ"u8, pe.ToArray().AsSpan(0, 2));
        Assert.Equal("BSJB"u8, pdb.ToArray().AsSpan(0, 4)); // portable, on every platform
    }

    [Theory]
    [InlineData("// mutate-disable-next-line", new[] { "+", "*" })]
    [InlineData("//mutate-disable-next-line -- a reason", new[] { "+", "*" })]
    [InlineData("// mutate-disable-next-line arith.plus-to-minus", new[] { "+" })]
    [InlineData("// mutate-disable-next-line arith.* -- arith.plus-to-minus alone would do", new[] { "+", "*" })]
    [InlineData("// mutate-disable-next-line rel.*, arith.mul-to-div", new[] { "*" })]
    [InlineData("// mutate-disable-next-line arith.mul-to-div,rel.*", new[] { "*" })]
    [InlineData("// mutate-disable-next-line rel.*\tarith.mul-to-div", new[] { "*" })]
    [InlineData("// mutate-disable-next-line rel.*", new string[0])]
    [InlineData("// mutate-disable-next-lines", new string[0])]
    [InlineData("// see mutate-disable-next-line", new string[0])]
    [InlineData("/* mutate-disable-next-line */", new string[0])]
    public void A_comment_turns_mutators_off_on_the_next_line_only(string comment, string[] ignored)
    {
        CSharpMutationResult result = TestCompiler.Mutate($$"""
            public static class C // another comment
            {
                {{comment}}
                public static int Two(int a, int b) => a * b + 1;
                public static int Three(int a, int b) => a * b + 2;
            }
            """);

        Assert.Equal(4, result.Mutants.Count);
        Assert.Equal(
            ignored,
            result.Mutants.Where(m => m.Status == MutantStatus.Ignored).Select(m =>
            {
                Assert.Equal(4, m.Location.StartLine);
                Assert.Equal("Disabled by a mutate-disable-next-line comment.", m.StatusReason);
                return m.Description[..1];
            }));
        using MutatedAssembly assembly = TestCompiler.Load(result);
        foreach (Mutant mutant in result.Mutants)
        {
            // An ignored mutant is not in the assembly: activating its id changes nothing.
            string method = mutant.Location.StartLine == 4 ? "Two" : "Three";
            object original = method == "Two" ? 13 : 14;
            Assert.Equal(mutant.Status == MutantStatus.Ignored, original.Equals(assembly.Call(mutant.Id, "C", method, 4, 3)));
        }
    }

    [Fact]
    public void Only_included_files_are_mutated_and_the_others_still_compile()
    {
        CSharpCompilation compilation = TestCompiler.Compile(
        [
            ("public static class A { public static int Run(int a) => B.Run(a) + 1; }", "src/A.cs"),
            ("public static class B { public static int Run(int a) => a + 2; }", "src/B.cs"),
            ("public static class G { public static int Run(int a) => a + 3; }", "src/G.g.cs"),
            ("public static class N { public static int Run(int a) => a + 4; }", ""),
        ]);

        Assert.Equal(["src/A.cs", "src/B.cs"], Files(new MutationFilter()));
        Assert.Equal(["src/B.cs"], Files(new MutationFilter { IncludeFiles = ["**/B.cs"] }));
        Assert.Equal(["src/A.cs"], Files(new MutationFilter { ExcludeFiles = ["**/B.cs"] }));
        Assert.Empty(Files(new MutationFilter { IncludeFiles = ["**/B.cs"], ExcludeFiles = ["src/*"] }));

        IEnumerable<string> Files(MutationFilter filter)
        {
            CSharpMutationResult result = TestCompiler.Mutate(compilation, new CSharpMutationOptions { Filter = filter });
            using MutatedAssembly assembly = TestCompiler.Load(result);
            Assert.Equal(4, assembly.Call(0, "A", "Run", 1));
            return result.Mutants.Select(m => m.FilePath);
        }
    }

    [Fact]
    public void The_paths_of_generator_output_are_left_alone_wherever_they_are()
    {
        CSharpCompilation compilation = TestCompiler.Compile(
        [
            ("public static class A { public static int Run(int a) => a + 1; }", "src/A.cs"),
            ("public static class B { public static int Run(int a) => a + 2; }", "Gen/B.cs"),
        ]);

        CSharpMutationResult result = TestCompiler.Mutate(compilation, new CSharpMutationOptions { GeneratorOutput = new HashSet<string> { "Gen/B.cs" } });

        Assert.Equal("src/A.cs", Assert.Single(result.Mutants).FilePath);
    }

    [Fact]
    public void A_mutated_assembly_ignores_warnings_as_errors_and_allows_unsafe_code()
    {
        CSharpCompilation compilation = TestCompiler.Compile("public static class C { public static int If(bool a) { if (a) { return 1; } return 2; } }");
        compilation = compilation.WithOptions(compilation.Options
            .WithGeneralDiagnosticOption(ReportDiagnostic.Error)
            .WithSpecificDiagnosticOptions([new("CS0162", ReportDiagnostic.Error), new("CS8019", ReportDiagnostic.Suppress), new("CS0168", ReportDiagnostic.Info)]));

        CSharpMutationResult result = TestCompiler.Mutate(compilation, new CSharpMutationOptions());

        Assert.Empty(result.UnresolvedErrors);
        Assert.Equal(0, result.RollbackRounds);
        CSharpCompilationOptions options = result.Compilation.Options;
        Assert.True(options.AllowUnsafe);
        Assert.Equal(ReportDiagnostic.Default, options.GeneralDiagnosticOption);
        Assert.Equal(ReportDiagnostic.Warn, options.SpecificDiagnosticOptions["CS0162"]);
        Assert.Equal(ReportDiagnostic.Suppress, options.SpecificDiagnosticOptions["CS8019"]);
        Assert.Equal(ReportDiagnostic.Info, options.SpecificDiagnosticOptions["CS0168"]);
        Assert.Null(options.StrongNameProvider);
        Assert.IsType<DesktopStrongNameProvider>(TestCompiler.Mutate(
            compilation.WithOptions(compilation.Options.WithCryptoKeyFile("key.snk").WithPublicSign(false)), new CSharpMutationOptions()).Compilation.Options.StrongNameProvider);
    }

    [Fact]
    public void The_runtime_switch_is_added_once_and_the_property_helpers_only_when_used()
    {
        CSharpCompilation compilation = TestCompiler.Compile("public sealed class C { private int _n; public void Post() { System.Threading.Interlocked.Increment(ref _n); } }");

        Assert.Equal(
            ["src/Sample.cs", "MutateNet.Runtime/MutantControl.g.cs", "MutateNet.Runtime/MutantControl.Count.g.cs"],
            TestCompiler.Mutate(compilation, new CSharpMutationOptions()).Compilation.SyntaxTrees.Select(t => t.FilePath));
        Assert.Equal(
            ["src/Sample.cs", "MutateNet.Runtime/MutantControl.g.cs", "MutateNet.Runtime/PropertyMutants.g.cs", "MutateNet.Runtime/MutantControl.Count.g.cs"],
            TestCompiler.Mutate(compilation, new CSharpMutationOptions { Filter = new MutationFilter { IncludeMutators = ["property.parallel.*"] } })
                .Compilation.SyntaxTrees.Select(t => t.FilePath));
    }

    [Fact]
    public void An_equivalent_mutant_records_its_line_and_the_filter_that_can_be_turned_off()
    {
        const string source = "public static class C\n{\n    public static int One(int a) => a * 1;\n}\n";

        CSharpMutationResult filtered = TestCompiler.Mutate(source);
        EquivalentMutant equivalent = Assert.Single(filtered.EquivalentMutants);

        Assert.Empty(filtered.Mutants);
        Assert.Equal(("src/Sample.cs", 3, "arith.mul-to-div", "a * 1", "a / 1"), (equivalent.FilePath, equivalent.Line, equivalent.MutatorId, equivalent.OriginalText, equivalent.ReplacementText));
        Assert.StartsWith("equivalent.", equivalent.FilterId, StringComparison.Ordinal);
        foreach (MutationFilter filter in new[] { new MutationFilter { KeepEquivalent = true }, new MutationFilter { DisabledEquivalentFilters = [equivalent.FilterId] }, new MutationFilter { DisabledEquivalentFilters = ["equivalent.*"] } })
        {
            CSharpMutationResult kept = TestCompiler.Mutate(source, filter);
            Assert.Equal("a / 1", Assert.Single(kept.Mutants).ReplacementText);
            Assert.Empty(kept.EquivalentMutants);
        }
    }

    [Fact]
    public void Every_step_is_timed_and_a_cancelled_run_stops()
    {
        CSharpCompilation compilation = TestCompiler.Compile("public static class C { public static int Add(int a, int b) => a + b; }");
        var timings = new PhaseTimings();
        var options = new CSharpMutationOptions { IlMutation = Il.IlMutationMode.All };

        CSharpMutationResult result = MutationEngine.Mutate(compilation, options, timings, TestContext.Current.CancellationToken);
        Assert.True(MutationEngine.Emit(result, new MemoryStream(), null, TestContext.Current.CancellationToken).Success);

        Assert.Equal(["bind-refs", "generate", "place", "il"], timings.Phases.Select(p => p.Key));
        Assert.ThrowsAny<OperationCanceledException>(() => MutationEngine.Mutate(compilation, new CSharpMutationOptions(), cancellationToken: new CancellationToken(canceled: true)));
        Assert.Throws<ArgumentNullException>("compilation", () => MutationEngine.Mutate(null!, options, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentNullException>("options", () => MutationEngine.Mutate(compilation, null!, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentNullException>("result", () => MutationEngine.Emit(null!, new MemoryStream(), null, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentNullException>("peStream", () => MutationEngine.Emit(result, null!, null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_second_emit_writes_the_same_mutants_again()
    {
        CSharpCompilation compilation = TestCompiler.Compile("public static class C { public static int Add(int a, int b) => a + b; }");
        CSharpMutationResult result = TestCompiler.Mutate(compilation, new CSharpMutationOptions { IlMutation = Il.IlMutationMode.All });
        Assert.Single(result.Mutants);
        using var pe = new MemoryStream();

        Assert.True(MutationEngine.Emit(result, pe, null, TestContext.Current.CancellationToken).Success);

        // The IL mutants are added by the first emit only: a second one must not list them twice.
        Assert.Single(result.Mutants);
        Assert.NotEqual(0, pe.Length);
    }

    [Theory]
    [InlineData("[System.Runtime.CompilerServices.ModuleInitializer] internal static void Start() { N = N + 1; }", true)]
    [InlineData("[System.Runtime.CompilerServices.ModuleInitializerAttribute] internal static void Start() { N = N + 1; }", true)]
    [InlineData("[global::System.Runtime.CompilerServices.ModuleInitializer] internal static void Start() { N = N + 1; }", true)]
    [InlineData("[System.Obsolete] internal static void Start() { N = N + 1; }", false)]
    [InlineData("internal static void Start() { N = N + 1; }", false)]
    [InlineData("static C() { N = N + 1; }", true)]
    [InlineData("public C() { N = N + 1; }", false)]
    [InlineData("static int s_n = N + 1;", true)]
    [InlineData("int s_n = N + 1;", false)]
    [InlineData("static int S { get; } = N + 1;", true)]
    [InlineData("static int S => N + 1;", false)]
    [InlineData("int S { get; } = N + 1;", false)]
    [InlineData("static System.Func<int> S = () => N + 1;", false)]
    public void Code_that_runs_once_per_process_is_marked(string member, bool once)
    {
        CSharpMutationResult result = TestCompiler.Mutate(
            TestCompiler.Compile("public class C { public static int N; " + member + " }"),
            new CSharpMutationOptions { Filter = Only("arith.plus-to-minus") });

        Assert.Equal(once, Assert.Single(result.Mutants).RunsOncePerProcess);
    }
}

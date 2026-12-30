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
    public void The_runtime_that_is_added_says_that_it_is_generated()
    {
        CSharpMutationResult result = TestCompiler.Mutate("public static class C { private static int s_n; public static int Next() => System.Threading.Interlocked.Increment(ref s_n); }",
            new MutationFilter { IncludeMutators = ["property.*"] });

        SyntaxTree[] added = [.. result.Compilation.SyntaxTrees.Skip(1)];

        Assert.True(added.Length > 1);
        Assert.All(added.Where(t => t.ToString().Contains("namespace MutateNet.Runtime", StringComparison.Ordinal)), t => Assert.StartsWith("// <auto-generated", t.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public void An_expression_that_breaks_the_flow_elsewhere_is_found_among_the_members_mutants()
    {
        CSharpMutationResult result = TestCompiler.Mutate("public static class C { public static int M(int a) { int n; if (true) { n = a * 2; } return n; } }");

        Assert.Empty(result.UnresolvedErrors);
        Assert.Equal(["bool.true-to-false: true => false [CS0165]", "arith.mul-to-div: a * 2 => a / 2"], MutantList.Of(result).Skip(1));
    }

    [Fact]
    public void A_mutant_that_is_off_does_not_stop_the_next_one_of_its_mutator()
    {
        CSharpMutationResult result = TestCompiler.Mutate("public static class C { public static int M(bool a) => a ? 1 : 2; }",
            new MutationFilter { ExcludeMutators = ["conditional.to-true"] });

        MutantList.Of(result, "conditional.").ShouldBe(["conditional.to-false: a => false", "conditional.negate: a => !(a)"]);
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
    [InlineData("/* mutate-disable-next-line */", new[] { "+", "*" })]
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
                Assert.StartsWith("Left out by mutate-disable-next-line (src/Sample.cs:3)", m.StatusReason);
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

        Assert.Equal(["bind-refs", "generate", "exclusions", "static-reads", "place", "il"], timings.Phases.Select(p => p.Key));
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
    [InlineData("CS0165", "public static int M(int p, bool a) { int n; if (a) { n = 1; a = false; } else { n = 2; } switch (p) { case < 1: return n; default: return 0; } }")]
    [InlineData("CS0170", "public struct S { public int N; } public static int M(int p, bool a) { S s; if (a) { s.N = 1; a = false; } else { s.N = 2; } switch (p) { case < 1: return s.N; default: return 0; } }")]
    [InlineData("CS0177", "public static int M(int p, bool a, out int n) { if (a) { n = 1; a = false; } else { n = 2; } switch (p) { case < 1: return 1; default: return 0; } }")]
    [InlineData("CS0171", "public struct S { public int N; public S(int p, bool a) { if (a) { N = 1; a = false; } else { N = 2; } switch (p) { case < 1: return; default: return; } } }")]
    [InlineData("CS0188", "public struct S { public int N; public S(int p, bool a) { if (a) { N = 1; a = false; } else { N = 2; } switch (p) { case < 1: ToString(); break; default: break; } N = 3; } }")]
    public void A_value_left_unassigned_is_blamed_on_the_mutant_that_removes_the_assignment(string code, string members)
    {
        // Before C# 11 a struct's constructor had to assign every field.
        CSharpCompilation compilation = TestCompiler.Compile("public static class C { " + members + " }", language: LanguageVersion.CSharp10);

        CSharpMutationResult result = TestCompiler.Mutate(compilation, new CSharpMutationOptions { Filter = Only("block.remove", "pattern.lt-to-le", "pattern.lt-to-ge") });

        // The error is also reported inside the copies of the switch that hold the pattern mutants.
        Assert.Empty(result.UnresolvedErrors);
        Mutant[] dropped = [.. result.Mutants.Where(m => m.Status == MutantStatus.CompileError)];
        Assert.Contains(dropped, m => m.OriginalText.EndsWith("= 1; a = false; }", StringComparison.Ordinal));
        Assert.All(dropped, m => Assert.Equal("block.remove", m.MutatorId));
        Assert.All(dropped, m => Assert.StartsWith(code + ":", m.StatusReason, StringComparison.Ordinal));
        Assert.Equal(2, result.Mutants.Count(m => m.MutatorId.StartsWith("pattern.", StringComparison.Ordinal) && m.Status == MutantStatus.Pending));
    }

    [Fact]
    public void A_mutant_that_does_not_compile_outside_any_member_is_rolled_back()
    {
        CSharpMutationResult result = TestCompiler.Mutate(
            "public class B(bool b) { public bool Value => b; } public class C(int a) : B(a is < 1 or > 9) { public static bool M(int a) => new C(a).Value; }");

        Mutant dropped = Assert.Single(result.Mutants, m => m.Status == MutantStatus.CompileError);
        Assert.Equal(("pattern.or-to-and", "CS8518"), (dropped.MutatorId, dropped.StatusReason![..6]));
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(false, assembly.Call(0, "C", "M", 1));
        Assert.Equal(true, assembly.Call(Assert.Single(result.Mutants, m => m.MutatorId == "pattern.lt-to-le").Id, "C", "M", 1));
    }

    [Fact]
    public void A_file_whose_only_mutant_does_not_compile_keeps_its_code()
    {
        CSharpMutationResult result = TestCompiler.Mutate("public static class C { public static bool M(int a) => a is < 1 or > 9; }", Only("pattern.or-to-and"));

        Assert.Equal(MutantStatus.CompileError, Assert.Single(result.Mutants).Status);
        Assert.Equal(1, result.RollbackRounds);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(true, assembly.Call(1, "C", "M", 10));
        Assert.Equal(false, assembly.Call(1, "C", "M", 9));
    }

    [Theory]
    [InlineData("public class Broken : Missing { public int N(int a) => a + 2; }", 0)] // outside any member
    [InlineData("public class Broken { public int N(int a) { Missing x; return a + 2; } }", 1)] // tried without the mutants of its member first
    [InlineData("public class Broken { public int N(int a) => a + 2; public Missing M() => null; }", 0)]
    public void The_projects_own_error_is_reported_without_those_of_mutants(string broken, int rounds)
    {
        // This class has a mutant that does not compile: "{ n = 1; a = false; }" removed.
        CSharpCompilation compilation = TestCompiler.Compile("public static class C { public static int One(bool a) { int n; if (a) { n = 1; a = false; } else { n = 2; } return n; } }")
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(broken, new CSharpParseOptions(LanguageVersion.Preview), "src/Broken.cs", cancellationToken: TestContext.Current.CancellationToken));
        CSharpMutationResult result = MutationEngine.Mutate(compilation, new CSharpMutationOptions(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Empty(result.UnresolvedErrors);

        CSharpEmitOutcome outcome = MutationEngine.Emit(result, new MemoryStream(), null, TestContext.Current.CancellationToken);

        Assert.False(outcome.Success);
        Assert.Equal("CS0246", Assert.Single(outcome.Errors).Id);
        Assert.Equal(rounds, result.RollbackRounds);
    }

    [Fact]
    public void A_project_without_files_is_emitted()
    {
        CSharpCompilation compilation = TestCompiler.Compile("public class C;").RemoveAllSyntaxTrees();
        CSharpMutationResult result = MutationEngine.Mutate(compilation, new CSharpMutationOptions(), cancellationToken: TestContext.Current.CancellationToken);

        CSharpEmitOutcome outcome = MutationEngine.Emit(result, new MemoryStream(), null, TestContext.Current.CancellationToken);

        Assert.True(outcome.Success);
        Assert.Empty(outcome.Errors);
        Assert.Empty(result.Mutants);
    }

    [Fact]
    public void Generated_files_are_named_by_the_generator_that_wrote_them()
    {
        string root = Path.Combine(Path.GetTempPath(), "mutate-generated", "App");
        string own = Path.Combine(root, "A.cs");
        string elsewhere = Path.Combine(root, "obj", "generated", "Gen", "Gen.Names", "N.g.cs");
        CSharpCompilation compilation = TestCompiler.Compile(
        [
            ("public static class A { public static int Add(int a, int b) => a + b; }", own),
            ("public static class N { public static int Add(int a, int b) => a + b; }", elsewhere),
            ("public static class G { public static int Add(int a, int b) => a + b; }", "Gen/Gen.Sums/G.g.cs"),
        ]);

        Assert.Equal(["A.cs", "generated/Gen/Gen.Sums/G.g.cs", "obj/generated/Gen/Gen.Names/N.g.cs"], Files(null));
        Assert.Equal(["A.cs", "Gen/Gen.Sums/G.g.cs", "generated/Gen/Gen.Names/N.g.cs"], Files(new HashSet<string> { elsewhere }));

        IEnumerable<string> Files(IReadOnlySet<string>? generatorOutput) =>
            TestCompiler.Mutate(compilation, new CSharpMutationOptions { ProjectDirectory = root, IlMutation = Il.IlMutationMode.All, GeneratorOutput = generatorOutput })
                .Mutants.Select(m => m.FilePath).Order(StringComparer.Ordinal);
    }

    [Fact]
    public void An_assembly_that_IL_mutation_cannot_read_keeps_its_source_mutants()
    {
        // Cecil needs the library to know the size of the enum in the attribute.
        using var library = new MemoryStream();
        CSharpCompilation marker = TestCompiler.Compile("public enum Kind : byte { One } public sealed class MarkerAttribute(Kind kind) : System.Attribute { public Kind Kind => kind; }").WithAssemblyName("Mutate.Marker");
        Assert.True(marker.Emit(library, cancellationToken: TestContext.Current.CancellationToken).Success);
        CSharpCompilation compilation = TestCompiler.Compile("public static class C { public static int Add(int a, int b) => a + b; }")
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText("[Marker(Kind.One)] public static class G { public static int Add(int a, int b) => a + b; }", new CSharpParseOptions(LanguageVersion.Preview), "G.g.cs", System.Text.Encoding.UTF8, TestContext.Current.CancellationToken));
        var options = new CSharpMutationOptions { IlMutation = Il.IlMutationMode.Generated };

        CSharpMutationResult inMemory = TestCompiler.Mutate(compilation.AddReferences(MetadataReference.CreateFromImage(library.ToArray())), options);

        Assert.Empty(inMemory.UnresolvedErrors);
        Assert.Equal("arith.plus-to-minus", Assert.Single(inMemory.Mutants).MutatorId);
        Assert.StartsWith("IL mutation failed, so only source mutants are tested: AssemblyResolutionException: ", Assert.Single(inMemory.Warnings), StringComparison.Ordinal);
        using MutatedAssembly assembly = TestCompiler.Load(inMemory);
        Assert.Equal(-1, assembly.Call(1, "C", "Add", 1, 2));

        DirectoryInfo directory = Directory.CreateTempSubdirectory("mutate-marker");
        try
        {
            string path = Path.Combine(directory.FullName, "Mutate.Marker.dll");
            File.WriteAllBytes(path, library.ToArray());
            CSharpMutationResult onDisk = TestCompiler.Mutate(compilation.AddReferences(MetadataReference.CreateFromFile(path)), options);
            Assert.Empty(onDisk.Warnings);
            Assert.Equal(["arith.plus-to-minus", "il.arith.add-to-sub"], onDisk.Mutants.Select(m => m.MutatorId));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void An_empty_interpolated_string_has_nothing_to_empty()
    {
        CSharpMutationResult result = TestCompiler.Mutate("public static class C { public static string M() => $\"\"; }");

        Assert.Empty(result.Mutants);
        Assert.Empty(result.EquivalentMutants);
    }

    [Fact]
    public void Every_mutant_of_a_condition_that_declares_a_variable_works_in_one_place()
    {
        CSharpMutationResult result = TestCompiler.Mutate(
            "public static class C { public static int M(string s) { if (int.TryParse(s, out int n) && n > 1) { return n; } return -1; } }",
            Only("conditional.to-true", "conditional.to-false", "conditional.negate", "logic.and-to-or"));
        using MutatedAssembly assembly = TestCompiler.Load(result);

        Assert.Equal(["conditional.to-true", "conditional.to-false", "conditional.negate", "logic.and-to-or"], result.Mutants.Select(m => m.MutatorId));
        Assert.Equal([5, -1, -1], Results(0));
        Assert.Equal([5, 1, 0], Results(1));
        Assert.Equal([-1, -1, -1], Results(2));
        Assert.Equal([-1, 1, 0], Results(3));
        Assert.Equal([5, 1, -1], Results(4));

        int[] Results(int id) => [.. new[] { "5", "1", "x" }.Select(s => (int)assembly.Call(id, "C", "M", s)!)];
    }

    [Fact]
    public void A_builder_of_the_users_own_is_shown_as_written() =>
        Assert.Equal("__builder - 1", Assert.Single(TestCompiler.Mutate("public static class C { public static int M(int __builder) => __builder + 1; }").Mutants).ReplacementText);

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
    [InlineData("static int S() { return L(); static int L() => N + 1; }", false)]
    [InlineData("static int s_n = L(() => N + 1); static int L(System.Func<int> f) => f();", false)]
    [InlineData("public static int operator +(C c) => N + 1;", false)]
    [InlineData("public int this[int i] => N + 1;", false)]
    public void Code_that_runs_once_per_process_is_marked(string member, bool once)
    {
        CSharpMutationResult result = TestCompiler.Mutate(
            TestCompiler.Compile("public class C { public static int N; " + member + " }"),
            new CSharpMutationOptions { Filter = Only("arith.plus-to-minus") });

        Assert.Equal(once, Assert.Single(result.Mutants).RunsOncePerProcess);
    }

    /// <summary>A static field's reads are recorded in B.cs and Main.cs; a member of Main.cs that reads it has a mutant that does not compile.</summary>
    private static CSharpMutationResult MutateReads(int firstMutantId = 5)
    {
        CSharpCompilation compilation = TestCompiler.Compile(
        [
            ("""
            public static partial class C
            {
                private static readonly int s_kept = 3 + 4 * 5;
                private static readonly int s_read = 1 + 2 * 3;
                private static readonly int s_next = 5 + 6 * 7;
            }
            """, "A.cs"),
            ("public static partial class C { public static int Read() => s_read; public static int Kept() => s_kept; public static int Next() => s_next; }", "B.cs"),
            ("""
            public static partial class C
            {
                public static bool Broken(int a) { if (s_read > 9) { return true; } return a is < 1 or > 9; }
                public static int Warned() { int unused; return s_kept; }
            }
            """, "Main.cs"),
            ("public static class Untouched { public static int Add(int a, int b) => a + b; }", "Untouched.cs"),
        ]);
        return MutationEngine.Mutate(compilation, new CSharpMutationOptions { FirstMutantId = firstMutantId }, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static Mutant[] OfLine(CSharpMutationResult result, int line) => [.. result.Mutants.Where(m => m.FilePath == "A.cs" && m.Location.StartLine == line)];

    [Fact]
    public void The_reads_in_a_member_with_an_error_are_no_longer_recorded()
    {
        CSharpMutationResult result = MutateReads();
        SyntaxTree untouched = result.Compilation.SyntaxTrees.Single(t => t.FilePath == "Untouched.cs");
        Assert.All(OfLine(result, 4), m => m.CoveredByReads.ShouldBeTrue());
        using var pe = new MemoryStream();

        MutationEngine.Emit(result, pe, null, TestContext.Current.CancellationToken).Success.ShouldBeTrue();

        string placed = string.Join('\n', result.Compilation.SyntaxTrees.Where(t => t.FilePath is "A.cs" or "B.cs" or "Main.cs"));
        (int First, int Last) Range(int line) => (OfLine(result, line).Min(m => m.Id), OfLine(result, line).Max(m => m.Id));
        string Recorded(string field, int line) => $"Read({field},{Range(line).First},{Range(line).Last})";
        Assert.Multiple(
            () => OfLine(result, 4).Length.ShouldBeGreaterThan(1),
            () => OfLine(result, 4).ShouldAllBe(m => !m.CoveredByReads),
            () => OfLine(result, 3).ShouldAllBe(m => m.CoveredByReads),
            () => OfLine(result, 5).ShouldAllBe(m => m.CoveredByReads),
            () => placed.ShouldNotContain(Recorded("s_read", 4)),
            () => placed.ShouldContain(Recorded("s_kept", 3)),
            () => placed.ShouldContain(Recorded("s_next", 5)),
            () => OfLine(result, 4).ShouldAllBe(m => placed.Contains($"MutantControl.Is({m.Id})")),
            () => OfLine(result, 3).ShouldAllBe(m => placed.Contains($"MutantControl.IsUnrecorded({m.Id})")),
            () => result.Mutants.Where(m => m.Status == MutantStatus.CompileError).Select(m => m.MutatorId).ShouldBe(["pattern.or-to-and"]),
            () => result.RollbackRounds.ShouldBe(1),
            () => result.Compilation.SyntaxTrees.Single(t => t.FilePath == "Untouched.cs").ShouldBeSameAs(untouched));
    }

    [Fact]
    public void The_runtime_is_parsed_as_the_first_file_is()
    {
        CSharpCompilation compilation = TestCompiler.Compile("class Empty;").RemoveAllSyntaxTrees().AddSyntaxTrees(
            CSharpSyntaxTree.ParseText("public static class A { public static int Add(int a, int b) => a + b; }", new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["FIRST"]), "A.cs", cancellationToken: TestContext.Current.CancellationToken),
            CSharpSyntaxTree.ParseText("public class B;", new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["LAST"]), "B.cs", cancellationToken: TestContext.Current.CancellationToken));

        CSharpMutationResult result = MutationEngine.Mutate(compilation, new CSharpMutationOptions(), cancellationToken: TestContext.Current.CancellationToken);

        result.Compilation.SyntaxTrees[^1].Options.PreprocessorSymbolNames.ShouldBe(["FIRST"]);
    }

    private static readonly SyntaxTree s_branches = CSharpSyntaxTree.ParseText("class C { int M(int a) { return N(a + 1); } int F = 1; }");

    /// <summary>The tree of <see cref="s_branches"/> with <c>a + 1</c> placed as the branch of mutant 7, at a site that holds 7 and 8, and an error there.</summary>
    private static (Diagnostic Error, SyntaxNode Root) Failing(string id, string at)
    {
        SyntaxNode root = s_branches.GetRoot();
        SyntaxNode sum = root.DescendantNodes().Single(n => n.ToString() == "a + 1" && n is Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionSyntax);
        root = root.ReplaceNode(sum, sum.WithAdditionalAnnotations(
            new SyntaxAnnotation(Placement.MutantPlacer.BranchAnnotationKind, "7"), new SyntaxAnnotation(Placement.MutantPlacer.SiteAnnotationKind, "7,8")));
        SyntaxTree tree = s_branches.WithRootAndOptions(root, s_branches.Options);
        return (Diagnostic.Create(new DiagnosticDescriptor(id, "", "", "", DiagnosticSeverity.Error, true), Location.Create(tree, new(tree.ToString().IndexOf(at, StringComparison.Ordinal), at.Length))), tree.GetRoot());
    }

    [Theory]
    [InlineData("CS0029", "a + 1", new[] { 7 }, new int[0])] // in the branch of a mutant
    [InlineData("CS0165", "a + 1", new[] { 8 }, new[] { 8 })] // the flow: those that fail on their own
    [InlineData("CS0165", "a + 1", new[] { 7, 8 }, new int[0])] // none does, so any of the member's may be it
    [InlineData("CS0029", "return", new[] { 7 }, new[] { 7 })] // in the member's own code
    [InlineData("CS0029", "F = 1", new int[0], new int[0])] // in a member without mutants
    [InlineData("CS0029", "class", new int[0], new[] { 7 })] // outside any member
    public void An_error_is_blamed_on_the_mutants_that_can_have_caused_it(string id, string at, int[] blamed, int[] failing)
    {
        (Diagnostic error, SyntaxNode root) = Failing(id, at);

        MutationEngine.Attribute(error, root, ids => [.. ids.Intersect(failing)]).ShouldBe(blamed);
    }

    [Theory]
    [InlineData(100, new int[0], 1)]
    [InlineData(100, new[] { 1 }, 9)]
    [InlineData(100, new[] { 100 }, 9)]
    [InlineData(100, new[] { 17, 18, 60 }, 28)]
    [InlineData(1, new[] { 1 }, 1)]
    [InlineData(3, new[] { 1, 2, 3 }, 6)]
    [InlineData(0, new int[0], 0)]
    public void The_mutants_that_do_not_compile_are_found_in_few_tries(int mutants, int[] broken, int most)
    {
        int tries = 0;

        int[] found = MutationEngine.Failing([.. Enumerable.Range(1, mutants).Reverse()], ids =>
        {
            tries++;
            return ids.Intersect(broken).Any();
        });

        Assert.Multiple(() => found.ShouldBe(broken), () => tries.ShouldBeLessThanOrEqualTo(most));
    }

    [Fact]
    public void Of_two_mutants_that_only_fail_together_the_later_one_is_taken_out()
    {
        // 4 fails with 2, 9 fails with 4 (which is gone by then) and 7 fails on its own.
        int[] found = MutationEngine.Failing([1, 2, 3, 4, 5, 6, 7, 8, 9], ids =>
            (ids.Contains(2) && ids.Contains(4)) || (ids.Contains(4) && ids.Contains(9)) || ids.Contains(7));

        found.ShouldBe([4, 7]);
    }
}

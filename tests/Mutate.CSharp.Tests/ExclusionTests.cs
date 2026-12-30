using Microsoft.CodeAnalysis.CSharp;
using MutateNet.Core;
using MutateNet.CSharp.Il;

namespace MutateNet.CSharp.Tests;

/// <summary>What attributes, comments and settings leave out in C#. Each source has one <c>a + b</c> a member, so the list of those left out says it all.</summary>
public sealed class ExclusionTests
{
    private const string Attribute = """
        namespace Own
        {
            [System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = true)]
            public sealed class ExcludeFromMutationCoverageAttribute(params string[] mutators) : System.Attribute
            {
                public string[] Mutators => mutators;
                public string? Reason { get; set; }
                public string? Scope { get; set; }
                public string? Target { get; set; }
            }
        }
        """;

    /// <summary>The members (or lines, when there are several mutants) with an ignored <c>arith.plus-to-minus</c>, in order.</summary>
    private static (string[] LeftOut, CSharpMutationResult Result) Run(string source, params string[] more)
    {
        CSharpCompilation compilation = TestCompiler.Compile([(source, "src/Sample.cs"), (Attribute, "src/Own.cs"), .. more.Select((text, i) => (text, $"src/More{i}.cs"))]);
        CSharpMutationResult result = TestCompiler.Mutate(compilation, new CSharpMutationOptions { GeneratorOutput = new HashSet<string>() });
        result.UnresolvedErrors.ShouldBeEmpty();
        return ([.. result.Mutants.Where(m => m.MutatorId == "arith.plus-to-minus" && m.Status == MutantStatus.Ignored).Select(m => m.OriginalText)], result);
    }

    private static MutantExclusion[] Named(CSharpMutationResult result) => [.. result.Exclusions.OrderBy(e => e.DeclaredLine)];

    [Fact]
    public void An_attribute_covers_what_it_stands_on()
    {
        (string[] leftOut, CSharpMutationResult result) = Run("""
            using Own;
            using System;
            [ExcludeFromMutationCoverage(Reason = "all of it")]
            public class Whole { public int M(int a) => a + 1; public class Inner { public int N(int a) => a + 2; } }
            [ExcludeFromMutationCoverage] public struct S { public int M(int a) => a + 3; }
            [Own.ExcludeFromMutationCoverageAttribute] public interface I { int M(int a) => a + 4; }
            public class C
            {
                [ExcludeFromMutationCoverage] public C(int a) => Value = a + 5;
                [ExcludeFromMutationCoverage] public int M(int a) => a + 6;
                [ExcludeFromMutationCoverage] public int Value { get => field + 7; set; }
                [ExcludeFromMutationCoverage] public event Action E { add => Console.Write(1 + Value); remove => Console.Write(2 + Value); }
                public int Kept(int a) => a + 8;
            }
            """);

        Assert.Multiple(
            () => leftOut.ShouldBe(["a + 1", "a + 2", "a + 3", "a + 4", "a + 5", "a + 6", "field + 7", "1 + Value", "2 + Value"]),
            () => result.Mutants.Single(m => m.OriginalText == "a + 8" && m.MutatorId == "arith.plus-to-minus").Status.ShouldBe(MutantStatus.Pending),
            () => result.Mutants.First(m => m.OriginalText == "a + 1").StatusReason.ShouldBe("Left out by [ExcludeFromMutationCoverage] (src/Sample.cs:3): all of it"),
            () => result.ExclusionProblems.ShouldBeEmpty());
    }

    [Fact]
    public void An_attribute_with_names_covers_those_mutators()
    {
        (string[] leftOut, CSharpMutationResult result) = Run("""
            using Own;
            public class C
            {
                private const string Group = "arith.*";
                [ExcludeFromMutationCoverage("arith.*", "string.to-empty")] public int A(int a) => a + "x".Length;
                [ExcludeFromMutationCoverage(Group)] public int B(int a) => a + 2;
                [ExcludeFromMutationCoverage(new[] { "rel.*", "arith.plus-to-minus" })] public int D(int a) => a + 3;
                [ExcludeFromMutationCoverage("rel.*")] [ExcludeFromMutationCoverage("arith.*")] public int E(int a) => a + 4;
                [ExcludeFromMutationCoverage("rel.*")] public int F(int a) => a + 5;
            }
            """);

        Assert.Multiple(
            () => leftOut.ShouldBe(["a + \"x\".Length", "a + 2", "a + 3", "a + 4"]),
            () => result.Mutants.Single(m => m.MutatorId == "string.to-empty").Status.ShouldBe(MutantStatus.Ignored),
            () => Named(result).Select(e => string.Join(' ', e.Mutators)).ShouldBe(["arith.* string.to-empty", "arith.*", "rel.* arith.plus-to-minus", "rel.*", "arith.*", "rel.*"]));
    }

    [Fact]
    public void An_attribute_covers_every_part_of_a_partial_type_or_member()
    {
        (string[] leftOut, _) = Run(
            """
            using Own;
            [ExcludeFromMutationCoverage] public partial class P { public int A(int a) => a + 1; }
            public partial class Q { [ExcludeFromMutationCoverage] public partial int M(int a); public int Kept(int a) => a + 2; }
            """,
            "public partial class P { public int B(int a) => a + 3; }",
            "public partial class Q { public partial int M(int a) => a + 4; }");

        leftOut.ShouldBe(["a + 1", "a + 3", "a + 4"], ignoreOrder: true);
    }

    [Theory]
    [InlineData("", new[] { "a + 1", "a + 2", "a + 3", "a + 4" })]
    [InlineData("""Scope = "namespace", Target = "~N:Bank.Domain" """, new[] { "a + 1", "a + 2" })]
    [InlineData("""Scope = "namespaceanddescendants", Target = "~N:Bank.Domain" """, new[] { "a + 1", "a + 2", "a + 3" })]
    [InlineData("""Scope = "type", Target = "~T:Bank.Domain.Money" """, new[] { "a + 1", "a + 2" })]
    [InlineData("""Scope = "type", Target = "T:Bank.Domain.Rules.Rule" """, new[] { "a + 3" })]
    [InlineData("""Scope = "Member", Target = "~M:Bank.Domain.Money.Round(System.Int32)" """, new[] { "a + 2" })]
    [InlineData("""Scope = "member", Target = "~M:Bank.Domain.Money.Add(System.Int32)" """, new[] { "a + 1" })]
    public void On_the_assembly_it_covers_the_project_or_its_target(string arguments, string[] expected)
    {
        (string[] leftOut, CSharpMutationResult result) = Run($$"""
            [assembly: Own.ExcludeFromMutationCoverage({{arguments}})]
            namespace Bank.Domain
            {
                public static class Money { public static int Add(int a) => a + 1; public static int Round(int a) => a + 2; }
            }
            namespace Bank.Domain.Rules { public static class Rule { public static int M(int a) => a + 3; } }
            namespace Bank { public static class Other { public static int M(int a) => a + 4; } }
            """);

        Assert.Multiple(() => leftOut.ShouldBe(expected), () => result.ExclusionProblems.ShouldBeEmpty());
    }

    [Theory]
    [InlineData("""Scope = "type", Target = "~T:Bank.Nowhere" """, "there is no \"~T:Bank.Nowhere\" in this project", false)]
    [InlineData("""Scope = "namespace", Target = "~N:Nowhere" """, "there is no \"~N:Nowhere\" in this project", false)]
    [InlineData("""Scope = "type" """, "Scope needs a Target", true)]
    [InlineData("""Target = "~T:Bank.C" """, "is none of namespace, namespaceanddescendants, type and member", true)]
    [InlineData("""Scope = "resource", Target = "~T:Bank.C" """, "Scope = \"resource\" is none of", true)]
    [InlineData("""Scope = "type", Target = "~M:Bank.C.M" """, "the Target of Scope = \"type\" starts with ~T:", true)]
    public void A_target_that_is_not_there_is_a_warning_and_a_wrong_scope_an_error(string arguments, string message, bool isError)
    {
        (string[] leftOut, CSharpMutationResult result) = Run($$"""
            [assembly: Own.ExcludeFromMutationCoverage({{arguments}})]
            namespace Bank { public static class C { public static int M(int a) => a + 1; } }
            """);

        ExclusionProblem problem = result.ExclusionProblems.ShouldHaveSingleItem();
        Assert.Multiple(
            () => leftOut.ShouldBeEmpty(),
            () => problem.Message.ShouldContain(message),
            () => problem.IsError.ShouldBe(isError),
            () => (problem.File, problem.Line).ShouldBe(("src/Sample.cs", 1)));
    }

    [Fact]
    public void Scope_in_place_and_a_value_that_is_no_text_are_errors()
    {
        (_, CSharpMutationResult result) = Run("""
            [Own.ExcludeFromMutationCoverage(Scope = "type", Target = "~T:C")]
            public static class C { [Own.ExcludeFromMutationCoverage(null!)] public static int M(int a) => a + 1; }
            """);

        result.ExclusionProblems.Select(p => $"{p.Line} {p.IsError} {p.Message}").ShouldBe(
        [
            "1 True [ExcludeFromMutationCoverage]: Scope and Target are for [assembly: ExcludeFromMutationCoverage] only; here it covers what it stands on.",
            "2 True [ExcludeFromMutationCoverage]: 'null!' is no text. Name a mutator, such as \"arith.*\".",
        ]);
    }

    [Fact]
    public void The_closest_wins_and_a_global_one_counts_as_if_on_its_target()
    {
        (string[] leftOut, _) = Run("""
            using Own;
            [assembly: ExcludeFromMutationCoverage(Scope = "member", Target = "~M:C.Global(System.Int32)")]
            // #START MUTATE_ENABLE_LINES
            // #END MUTATE_ENABLE_LINES
            [ExcludeFromMutationCoverage]
            public static class C
            {
                public static int Out(int a) => a + 1;
                // #START MUTATE_ENABLE_LINES arith.*
                public static int In(int a) => a + 2;
                public static int Line(int a) => a + 3; // mutate-disable-line arith.*
                // mutate-disable-next-line
                public static int Next(int a) => a + 4;
                [ExcludeFromMutationCoverage("arith.*")] public static int Method(int a) => a + 5;
                public static int Global(int a) => a + 6;
                #region MUTATE_DISABLE_LINES rel.* -- another mutator
                public static int Region(int a) => a + 7;
                #endregion
                #region MUTATE_DISABLE_LINES
                public static int Region2(int a) => a + 8;
                #endregion
                // #END MUTATE_ENABLE_LINES
            }
            """);

        leftOut.ShouldBe(["a + 1", "a + 3", "a + 4", "a + 5", "a + 6", "a + 8"]);
    }

    /// <summary>The lines that Stryker.NET 5.2.0 ignores in the same source (run of Dec 29, 2026).</summary>
    [Fact]
    public void Strykers_comments_and_ignore_methods_leave_out_what_they_do_in_Stryker()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            public static class C
            {
                // Stryker disable once Arithmetic : one
                public static int G(int a, int b) => a + b;
                public static int H(int a, int b)
                {
                    // Stryker disable Arithmetic, Equality : two
                    int c = a + b;
                    bool d = a > b;
                    if (d)
                    {
                        c = a * b;
                        // Stryker restore Arithmetic
                        c = a / b;
                    }
                    c = a - b;
                    // Stryker disable once all
                    c = a + 1; c = a + 2;
                    // Stryker restore all
                    return c * 2; // Stryker disable all
                }
                public static int I(int a) { Log(a + 1, new List<int> { 1 }); Console.WriteLine("x" + a); return a + 1; }
                static void Log(int a, object b) { }
            }
            """;

        CSharpMutationResult result = TestCompiler.Mutate(TestCompiler.Compile(source), new CSharpMutationOptions { Filter = new MutationFilter { IgnoreMethods = ["Log", "Console.Write*"] } });

        Mutant[] arithmetic = [.. result.Mutants.Where(m => m.MutatorId.StartsWith("arith.", StringComparison.Ordinal))];
        Assert.Multiple(
            () => arithmetic.Where(m => m.Status == MutantStatus.Ignored).Select(m => (m.Location.StartLine, m.OriginalText)).Distinct()
                .ShouldBe([(6, "a + b"), (10, "a + b"), (14, "a * b"), (18, "a - b"), (20, "a + 1"), (20, "a + 2"), (24, "a + 1")]),
            () => arithmetic.Where(m => m.Status != MutantStatus.Ignored).Select(m => (m.Location.StartLine, m.OriginalText)).Distinct()
                .ShouldBe([(16, "a / b"), (22, "c * 2"), (24, "a + 1")]),
            () => result.Mutants.Where(m => m.Location.StartLine == 11 && m.MutatorId.StartsWith("rel.", StringComparison.Ordinal)).ShouldAllBe(m => m.Status == MutantStatus.Ignored),
            () => result.Mutants.First(m => m.Location.StartLine == 6 && m.Status == MutantStatus.Ignored).StatusReason.ShouldNotBeNull().ShouldEndWith(": one"),
            () => result.Mutants.Where(m => m.Location.StartLine == 24 && m.OriginalText.Contains("WriteLine", StringComparison.Ordinal) && m.MutatorId == "stmt.remove-call").ShouldAllBe(m => m.Status == MutantStatus.Ignored),
            () => result.ExclusionProblems.ShouldBeEmpty());
    }

    [Fact]
    public void A_name_that_Stryker_does_not_have_is_a_warning()
    {
        CSharpMutationResult result = TestCompiler.Mutate("""
            public static class C
            {
                // Stryker disable once Arithmetics
                public static int M(int a) => a + 1;
            }
            """);

        ExclusionProblem problem = result.ExclusionProblems.ShouldHaveSingleItem();
        Assert.Multiple(
            () => (problem.Line, problem.IsError).ShouldBe((3, false)),
            () => problem.Message.ShouldContain("Arithmetics"),
            () => result.Mutants.ShouldAllBe(m => m.Status == MutantStatus.Pending));
    }

    [Theory]
    [InlineData("Log")]
    [InlineData("*Log*")]
    [InlineData("Logger.Log")]
    [InlineData("ArgumentException.ctor")]
    [InlineData("*Exception.ctor")]
    [InlineData("Nothing")]
    public void Ignored_methods_have_no_mutants_in_their_calls(string pattern)
    {
        const string source = """
            using System;
            public sealed class Logger { public static void Log(int a) { } }
            public static class C
            {
                static void Log(int a) { }
                public static void A(int a) { Log(a + 1); }
                public static void B(int a) { Logger.Log(a + 2); }
                public static void D(int a) { throw new ArgumentException("x" + a); }
                public static int E(int a) => a + 4;
            }
            """;

        CSharpMutationResult result = TestCompiler.Mutate(source, new MutationFilter { IgnoreMethods = [pattern] });

        Mutant[] ignored = [.. result.Mutants.Where(m => m.Status == MutantStatus.Ignored)];
        Assert.Multiple(
            () => ignored.ShouldAllBe(m => m.StatusReason == MethodPattern.Reason(pattern)),
            () => result.Mutants.Where(m => m.Location.StartLine == 9).ShouldAllBe(m => m.Status == MutantStatus.Pending),
            () => ignored.Select(m => m.Location.StartLine).Distinct().ShouldBe(pattern switch
            {
                "Log" or "*Log*" => [6, 7],
                "Logger.Log" => [7],
                "Nothing" => [],
                _ => [8],
            }));
    }

    [Fact]
    public void Texts_in_patterns_get_mutants_that_compile_and_change_the_match()
    {
        const string source = """
            using System;
            public static class C
            {
                public static bool Is(string x) => x is "a" or "b";
                public static int Arm(string x) => x switch { "c" => 1, "d" or "e" => 2, _ => 3 };
                public static int Case(string x) { switch (x) { case "f": return 1; case "g" or "h": return 2; default: return 3; } }
                public static bool Property(Uri x) => x is { Scheme: "http" };
                public static bool Empty(string x) => x is "";
            }
            """;

        CSharpMutationResult result = TestCompiler.Mutate(source);

        Mutant[] texts = [.. result.Mutants.Where(m => m.MutatorId.StartsWith("string.", StringComparison.Ordinal))];
        using MutatedAssembly assembly = TestCompiler.Load(result);
        int Id(string original) => texts.Single(m => m.OriginalText == original).Id;
        Assert.Multiple(
            () => texts.Select(m => m.OriginalText).ShouldBe(["\"a\"", "\"b\"", "\"c\"", "\"d\"", "\"e\"", "\"g\"", "\"h\"", "\"http\"", "\"\""]),
            () => texts.ShouldAllBe(m => m.Status == MutantStatus.Pending),
            () => (assembly.Call(0, "C", "Is", "a"), assembly.Call(Id("\"a\""), "C", "Is", "a"), assembly.Call(Id("\"a\""), "C", "Is", "")).ShouldBe((true, false, true)),
            () => (assembly.Call(0, "C", "Arm", "e"), assembly.Call(Id("\"e\""), "C", "Arm", "e")).ShouldBe((2, 3)),
            () => (assembly.Call(0, "C", "Case", "g"), assembly.Call(Id("\"g\""), "C", "Case", "g")).ShouldBe((2, 3)),
            () => assembly.Call(Id("\"\""), "C", "Empty", "").ShouldBe(false));
    }

    [Fact]
    public void Linq_on_an_immutable_array_has_the_mutants_of_an_enumerable()
    {
        CSharpMutationResult result = TestCompiler.Mutate("""
            using System.Collections.Immutable;
            using System.Linq;
            public static class C
            {
                public static int First(ImmutableArray<int> x) => x.First();
                public static bool Any(ImmutableArray<int> x) => x.Any(i => i == 2);
                public static int Last(ImmutableArray<int> x) => x.Last();
            }
            """);

        using MutatedAssembly assembly = TestCompiler.Load(result);
        Mutant[] linq = [.. result.Mutants.Where(m => m.MutatorId.StartsWith("linq.", StringComparison.Ordinal))];
        var values = System.Collections.Immutable.ImmutableArray.Create(1, 2, 3);
        Assert.Multiple(
            () => linq.Select(m => m.Location.StartLine).Distinct().ShouldBe([5, 6, 7]),
            () => linq.ShouldAllBe(m => m.Status == MutantStatus.Pending),
            () => linq.Where(m => m.ReplacementText.Contains("Last()", StringComparison.Ordinal)).Select(m => assembly.Call(m.Id, "C", "First", values)).ShouldContain(3));
    }

    /// <summary>Every new mutant, active in the mutated assembly, does what the same edit in the source does.</summary>
    [Fact]
    public void Mutants_of_texts_in_patterns_and_of_immutable_arrays_are_those_of_edits_by_hand()
    {
        const string source = """
            using System;
            using System.Collections.Immutable;
            using System.Linq;
            public static class C
            {
                public static string Run(string x)
                {
                    ImmutableArray<string> all = [x, "b", "zz"];
                    var u = new UriBuilder(x == "" ? "ftp" : "http", "h").Uri;
                    int two = x switch { "c" => 1, "d" or "e" => 2, "" => 4, _ => 3 };
                    int three; switch (x) { case "f": three = 1; break; case "g" or "h": three = 2; break; default: three = 3; break; }
                    return string.Join(' ', x is "a" or "b", x is not "c", two, three, u is { Scheme: "http" }, (x, two) is ("d", 2),
                        all.First(), all.Last(), all.Any(i => i == "a"), all.All(i => i != "c"), all.Select(i => i + "!").First(), all.Where(i => i != "b").Count());
                }
            }
            """;
        string text = source.ReplaceLineEndings("\n");
        CSharpMutationResult result = TestCompiler.Mutate(text);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        string[] inputs = ["a", "b", "c", "d", "e", "f", "g", "h", ""];
        string[] Outcomes(Func<string, object?> run) => [.. inputs.Select(i =>
        {
            try
            {
                return (string)run(i)!;
            }
            catch (System.Reflection.TargetInvocationException ex)
            {
                return ex.InnerException!.GetType().Name;
            }
        })];
        Mutant[] mutants = [.. result.Mutants.Where(m => m.Status == MutantStatus.Pending
            && (m.MutatorId.StartsWith("linq.", StringComparison.Ordinal) || (m.MutatorId.StartsWith("string.", StringComparison.Ordinal) && m.OriginalText.StartsWith('"'))))];

        string[] wrong = [.. mutants.Where(mutant =>
        {
            string edited = text[..mutant.Location.SpanStart] + mutant.ReplacementText + text[(mutant.Location.SpanStart + mutant.Location.SpanLength)..];
            using MutatedAssembly plain = TestCompiler.Load(TestCompiler.Mutate(edited, new MutationFilter { ExcludeMutators = ["*"] }));
            return !Outcomes(i => assembly.Call(mutant.Id, "C", "Run", i)).SequenceEqual(Outcomes(i => plain.Call(0, "C", "Run", i)));
        }).Select(m => $"{m.MutatorId} {m.OriginalText} -> {m.ReplacementText}")];

        Assert.Multiple(() => mutants.Length.ShouldBeGreaterThan(25), () => wrong.ShouldBeEmpty());
    }

    [Fact]
    public void Mutants_in_IL_follow_the_source_the_attribute_and_the_generated_file()
    {
        const string source = Attribute + """
            [Own.ExcludeFromMutationCoverage("il.arith.*")]
            public static partial class Out { public static int A(int a) => a + 1; }
            public static partial class Kept
            {
                public static int A(int a) => a + 2; // mutate-disable-line il.arith.*
                public static int B(int a) => a + 3;
            }
            """;
        const string generated = "public static partial class Out { public static int G(int a) => a + 4; }\npublic static partial class Kept { public static int G(int a) => a + 5; }";
        CSharpMutationResult result = TestCompiler.Mutate(
            TestCompiler.Compile([(source, "src/C.cs"), (generated, "obj/Gen/X.g.cs")]),
            new CSharpMutationOptions { IlMutation = IlMutationMode.All, GeneratorOutput = new HashSet<string> { "obj/Gen/X.g.cs" } });
        var suppressor = new MutantSuppressor(_ => null);

        MutationBuildResult applied = suppressor.Apply(
            new MutationBuildResult { ProjectName = "p", ProjectPath = "p", Language = "csharp", Timings = new PhaseTimings(), Mutants = result.Mutants, Exclusions = result.Exclusions },
            new MutationFilter(),
            path => path == "src/C.cs" ? source : null);

        Mutant[] il = [.. applied.Mutants.Where(m => m.MutatorId == "il.arith.add-to-sub")];
        string LineOf(Mutant m) => (m.FilePath == "src/C.cs" ? source : generated).Split('\n')[m.Location.StartLine - 1];
        Assert.Multiple(
            () => il.Where(m => m.Status == MutantStatus.Ignored).Select(m => LineOf(m)[(LineOf(m).IndexOf("a + ", StringComparison.Ordinal) + 4)..][..1]).Order().ShouldBe(["1", "2", "4"]),
            () => il.Where(m => m.Status != MutantStatus.Ignored).Select(m => LineOf(m)[(LineOf(m).IndexOf("a + ", StringComparison.Ordinal) + 4)..][..1]).Order().ShouldBe(["3", "5"]));
    }
}

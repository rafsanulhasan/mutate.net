using MutateNet.Core;

namespace MutateNet.FSharp.Tests;

/// <summary>What <c>[&lt;ExcludeFromMutationCoverage>]</c> and <c>ignoreMethods</c> leave out in F#.</summary>
public sealed class ExclusionTests
{
    private const string Attribute = """
        namespace Own

        [<System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = true)>]
        type ExcludeFromMutationCoverageAttribute([<System.ParamArray>] mutators: string array) =
            inherit System.Attribute()
            member _.Mutators = mutators
            member val Reason = "" with get, set
            member val Scope = "" with get, set
            member val Target = "" with get, set


        """;

    /// <summary>The <c>a + n</c> of a source that its attributes leave out, in order.</summary>
    private static (string[] LeftOut, IReadOnlyList<MutantExclusion> Exclusions, IReadOnlyList<ExclusionProblem> Problems) Run(string source)
    {
        source = (Attribute + source).ReplaceLineEndings("\n");
        (IReadOnlyList<MutantExclusion> exclusions, IReadOnlyList<ExclusionProblem> problems) = FSharpCode.Exclusions(source);
        var index = new MutantExclusions(exclusions);
        return (
            [.. FSharpCode.Find(source, id => id == "arith.plus-to-minus").Where(c =>
            {
                string before = source[..c.Start];
                return index.Find("Test.fs", before.Count(x => x == '\n') + 1, c.Start - before.LastIndexOf('\n'), c.MutatorId) is not null;
            }).Select(c => source[c.Start..c.End])],
            exclusions,
            problems);
    }

    [Fact]
    public void An_attribute_covers_what_it_stands_on()
    {
        (string[] leftOut, _, IReadOnlyList<ExclusionProblem> problems) = Run("""
            [<ExcludeFromMutationCoverage(Reason = "all of it")>]
            module Whole =
                let m a = a + 1
                type T() =
                    member _.N a = a + 2

            module Some =
                [<ExcludeFromMutationCoverage>]
                let f a = a + 3

                let kept a = a + 4

                [<ExcludeFromMutationCoverageAttribute>]
                type R = { V: int } with member r.M a = a + 5

                type C(value: int) =
                    [<ExcludeFromMutationCoverage>]
                    let field a = a + 6
                    let mutable stored = 0
                    [<ExcludeFromMutationCoverage>]
                    member _.M a = field a + (a + 7)
                    [<ExcludeFromMutationCoverage>]
                    member _.P with get () = value + 8 and set a = stored <- a + 9
                    [<ExcludeFromMutationCoverage>]
                    member val Q = value + 10 with get, set
                    [<ExcludeFromMutationCoverage>]
                    new() = C(1 + 11)
                    member _.Kept a = a + 12
            """);

        Assert.Multiple(
            () => problems.ShouldBeEmpty(),
            () => leftOut.ShouldBe(["a + 1", "a + 2", "a + 3", "a + 5", "a + 6", "field a + (a + 7)", "a + 7", "value + 8", "a + 9", "value + 10", "1 + 11"], ignoreOrder: true));
    }

    [Fact]
    public void An_attribute_with_names_covers_those_mutators()
    {
        (string[] leftOut, IReadOnlyList<MutantExclusion> exclusions, IReadOnlyList<ExclusionProblem> problems) = Run("""
            module M =
                [<ExcludeFromMutationCoverage("arith.*", "string.*", Reason = "why")>]
                let f a = a + 1

                [<ExcludeFromMutationCoverage([| "rel.*"; "bool.*" |])>]
                [<ExcludeFromMutationCoverage("arith.plus-to-minus")>]
                let g a = a + 2

                [<ExcludeFromMutationCoverage("rel.*")>]
                let h a = a + 3
            """);

        Assert.Multiple(
            () => problems.ShouldBeEmpty(),
            () => leftOut.ShouldBe(["a + 1", "a + 2"]),
            () => exclusions.Select(e => string.Join(' ', e.Mutators)).ShouldBe(["arith.* string.*", "rel.* bool.*", "arith.plus-to-minus", "rel.*"]),
            () => exclusions[0].StatusReason.ShouldBe("Left out by [<ExcludeFromMutationCoverage>] (Test.fs:12): why"));
    }

    [Theory]
    [InlineData("", new[] { "a + 1", "a + 2", "a + 3", "a + 4" })]
    [InlineData("""Scope = "namespace", Target = "~N:Bank.Domain" """, new[] { "a + 1", "a + 2" })]
    [InlineData("""Scope = "namespaceanddescendants", Target = "~N:Bank.Domain" """, new[] { "a + 1", "a + 2", "a + 3" })]
    [InlineData("""Scope = "type", Target = "~T:Bank.Domain.Money" """, new[] { "a + 1" })]
    [InlineData("""Scope = "type", Target = "~T:Bank.Domain.Rounding" """, new[] { "a + 2" })]
    [InlineData("""Scope = "member", Target = "~M:Bank.Domain.Rounding.up(System.Int32)" """, new[] { "a + 2" })]
    [InlineData("""Scope = "member", Target = "~M:Bank.Domain.Money.Add(System.Int32)" """, new[] { "a + 1" })]
    public void On_the_assembly_it_covers_the_project_or_its_target(string arguments, string[] expected)
    {
        (string[] leftOut, _, IReadOnlyList<ExclusionProblem> problems) = Run($$"""
            [<assembly: ExcludeFromMutationCoverage({{arguments}})>]
            do ()

            namespace Bank.Domain
            type Money() =
                member _.Add(a: int) = a + 1

            module Rounding =
                let up (a: int) = a + 2

            namespace Bank.Domain.Rules
            module Rule =
                let m (a: int) = a + 3

            namespace Bank
            module Other =
                let m (a: int) = a + 4
            """);

        Assert.Multiple(() => problems.ShouldBeEmpty(), () => leftOut.ShouldBe(expected));
    }

    [Theory]
    [InlineData("""[<assembly: ExcludeFromMutationCoverage(Scope = "type", Target = "~T:Nowhere")>]""", "there is no \"~T:Nowhere\" in this project", false)]
    [InlineData("""[<assembly: ExcludeFromMutationCoverage(Scope = "type", Target = "~M:X.Y")>]""", "starts with ~T:", true)]
    [InlineData("""[<assembly: ExcludeFromMutationCoverage(Text)>]""", "write the name of a mutator as a text", true)]
    public void What_is_wrong_is_told(string attribute, string message, bool isError)
    {
        ExclusionProblem problem = Run($"module Names =\n    [<Literal>]\n    let Text = \"arith.*\"\n\nopen Names\n\nmodule M =\n    {attribute}\n    do ()\n    let f a = a + 1\n").Problems.ShouldHaveSingleItem();

        Assert.Multiple(() => problem.Message.ShouldContain(message), () => problem.IsError.ShouldBe(isError), () => problem.Line.ShouldBe(18));
    }

    [Theory]
    [InlineData("log", new[] { 5, 6, 7, 11 })]
    [InlineData("Logger.Write*", new[] { 8 })]
    [InlineData("ArgumentException.ctor", new[] { 9 })]
    [InlineData("*Exception.ctor", new[] { 9 })]
    [InlineData("nothing", new int[0])]
    public void Ignored_methods_have_no_mutants_in_their_calls(string pattern, int[] lines)
    {
        const string source = """
            module M
            open System
            let log (a: int) = ()
            type Logger() = static member WriteLine(a: int) = ()
            let a1 a = log (a + 1)
            let a2 a = a + 2 |> log
            let a3 a = log (a + 3) |> ignore
            let a4 a = Logger.WriteLine(a + 4)
            let a5 a = raise (ArgumentException("x" + string (a + 5)))
            let a6 a = a + 6
            let a7 a = if a > 1 then log (a + 7)
            """;

        List<FSharpCandidate> found = FSharpCode.Find(source.ReplaceLineEndings("\n"), typed: true, ignoreMethods: [pattern]);

        int Line(FSharpCandidate c) => source.ReplaceLineEndings("\n")[..c.Start].Count(x => x == '\n') + 1;
        Assert.Multiple(
            () => found.Where(c => c.IgnoredMethod is not null).Select(Line).Distinct().Order().ShouldBe(lines),
            () => found.Where(c => c.IgnoredMethod is not null).ShouldAllBe(c => c.IgnoredMethod == pattern),
            () => found.Where(c => Line(c) == 11 && c.MutatorId.StartsWith("rel.", StringComparison.Ordinal)).ShouldAllBe(c => c.IgnoredMethod == null));
    }
}

using System.Text.RegularExpressions;
using MutateNet.Core;
using MutateNet.CSharp.Mutators;

namespace MutateNet.CSharp.Tests;

public sealed class RegexMutatorTests
{
    private static string[] Mutate(string pattern, RegexOptions options = RegexOptions.None) =>
        [.. RegexPatternMutations.Mutate(pattern, options).Select(m => $"{m.Descriptor.Id}:{m.Pattern}")];

    [Fact]
    public void Anchors_and_quantifiers_are_mutated() =>
        Assert.Equal(
            [
                "regex.anchor-removal:ab+c$", "regex.quantifier-removal:^abc$", "regex.quantifier-to-lazy:^ab+?c$",
                "regex.quantifier-quantity:^ab{0,}c$", "regex.quantifier-quantity:^ab{2,}c$", "regex.anchor-removal:^ab+c",
            ],
            Mutate("^ab+c$"));

    [Fact]
    public void Bounded_quantifiers_move_each_bound() =>
        Assert.Equal(
            ["a", "a{2,3}?", "a{1,3}", "a{3,3}", "a{2,2}", "a{2,4}"],
            Mutate("a{2,3}").Select(m => m[(m.IndexOf(':', StringComparison.Ordinal) + 1)..]));

    [Fact]
    public void Character_classes_and_shorthands_are_mutated()
    {
        string[] mutations = Mutate(@"[a-c\d]");
        Assert.Contains(@"regex.class-negation:[^a-c\d]", mutations);
        Assert.Contains(@"regex.class-child-removal:[\d]", mutations);
        Assert.Contains(@"regex.class-child-removal:[a-c]", mutations);
        Assert.Contains(@"regex.class-to-any:[\w\W]", mutations);
        Assert.Contains(@"regex.class-range:[b-c\d]", mutations);
        Assert.Contains(@"regex.class-range:[a-b\d]", mutations);
        Assert.Contains(@"regex.shorthand-negation:[a-c\D]", mutations);
        Assert.Contains(@"regex.shorthand-nullification:[a-cd]", mutations);
    }

    [Fact]
    public void Groups_lookarounds_and_unicode_categories_are_mutated()
    {
        string[] mutations = Mutate(@"(a)(?=b)(?<!c)\p{L}");
        Assert.Contains(@"regex.group-to-noncapturing:(?:a)(?=b)(?<!c)\p{L}", mutations);
        Assert.Contains(@"regex.lookaround-negation:(a)(?!b)(?<!c)\p{L}", mutations);
        Assert.Contains(@"regex.lookaround-negation:(a)(?=b)(?<=c)\p{L}", mutations);
        Assert.Contains(@"regex.unicode-negation:(a)(?=b)(?<!c)\P{L}", mutations);
    }

    [Fact]
    public void Mutations_that_do_not_parse_are_dropped() =>
        // Without the group, \1 refers to nothing.
        Assert.DoesNotContain("regex.group-to-noncapturing:(?:a)\\1", Mutate(@"(a)\1"));

    [Theory]
    [InlineData(@"(?x) a b # comment", RegexOptions.None)]
    [InlineData(@"a b", RegexOptions.IgnorePatternWhitespace)]
    [InlineData(@"(?(a)b|c)", RegexOptions.None)]
    public void Patterns_the_parser_does_not_follow_are_left_alone(string pattern, RegexOptions options) =>
        Assert.Empty(Mutate(pattern, options));

    [Fact]
    public void Regex_constructor_and_static_patterns_are_mutated_in_place()
    {
        CSharpMutationResult result = TestCompiler.Mutate("""
            using System.Text.RegularExpressions;
            namespace Sample;
            public static class R
            {
                private static readonly Regex s_digits = new(@"^\d+$");
                public static bool Digits(string s) => s_digits.IsMatch(s);
                public static bool Word(string s) => Regex.IsMatch(s, "^[a-z]+$", RegexOptions.IgnoreCase);
                public static string Plain() => "^not a pattern$";
            }
            """);
        Assert.Empty(result.UnresolvedErrors);
        Assert.Contains(result.Mutants, m => m.MutatorId == "regex.anchor-removal" && m.Location.StartLine == 5);
        Assert.Contains(result.Mutants, m => m.MutatorId == "regex.class-negation" && m.Location.StartLine == 7);
        Assert.DoesNotContain(result.Mutants, m => m.MutatorId.StartsWith("regex.", StringComparison.Ordinal) && m.Location.StartLine == 8);

        using MutatedAssembly assembly = TestCompiler.Load(result);
        int negated = result.Mutants.First(m => m.MutatorId == "regex.class-negation").Id;
        Assert.Equal(true, assembly.Call(0, "Sample.R", "Word", "Abc"));
        Assert.Equal(false, assembly.Call(negated, "Sample.R", "Word", "Abc"));
    }
}

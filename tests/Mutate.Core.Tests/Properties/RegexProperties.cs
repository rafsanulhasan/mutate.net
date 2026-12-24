using System.Text.RegularExpressions;
using CsCheck;

namespace MutateNet.Core.Tests.Properties;

public sealed class RegexProperties
{
    private static readonly Gen<string> s_atom = Gen.OneOf(
        "a", "b", "7", ".", @"\d", @"\W", @"\.", @"\x41", @"\p{Lu}", "[ab]", "[^a-c]", @"[a-z\d_]", "[]x]", "[a-y-[c-e]]", "é");

    private static readonly Gen<string> s_quantifier = Gen.Select(
        Gen.OneOf("", "", "*", "+", "?", "{2}", "{2,}", "{1,3}", "{0,0}"),
        Gen.Bool,
        (quantifier, lazy) => quantifier.Length > 0 && lazy ? quantifier + "?" : quantifier);

    /// <summary>Patterns .NET accepts, put together from their parts.</summary>
    private static readonly Gen<string> s_pattern = Gen.Recursive<string>((depth, inner) =>
    {
        Gen<string> group = Gen.Select(Gen.OneOf("(", "(?:", "(?<n>", "(?=", "(?!", "(?<=", "(?<!", "(?i:"), inner, (open, text) => open + text + ")");
        Gen<string> part = Gen.OneOf(
            Gen.Select(depth > 2 ? s_atom : Gen.Frequency((3, s_atom), (1, group)), s_quantifier, string.Concat),
            Gen.OneOf("^", "$", @"\b", "|"));
        return part.Array[1, 4].Select(string.Concat);
    });

    [Fact]
    public void Every_mutation_parses_differs_and_comes_once() =>
        s_pattern.Sample(
            pattern =>
            {
                string[] mutated = [.. RegexPatternMutations.Mutate(pattern, RegexOptions.None).Select(m => m.Pattern)];
                Assert.All(mutated, m => _ = new Regex(m));
                Assert.DoesNotContain(pattern, mutated);
                Assert.Equal(mutated.Distinct(), mutated);
            },
            iter: 500);

    [Fact]
    public void What_stands_around_a_pattern_does_not_change_its_mutations() =>
        s_pattern.Sample(
            pattern =>
            {
                string[] alone = [.. RegexPatternMutations.Mutate(pattern, RegexOptions.None).Select(m => $"{m.Descriptor.Id} z{m.Pattern}z")];
                string[] inside = [.. RegexPatternMutations.Mutate("z" + pattern + "z", RegexOptions.None).Select(m => $"{m.Descriptor.Id} {m.Pattern}")];
                Assert.Equal(alone, inside);
            },
            iter: 500);
}

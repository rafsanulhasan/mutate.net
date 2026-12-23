using System.Text.RegularExpressions;

namespace MutateNet.Core.Tests;

public sealed class RegexPatternMutationsTests
{
    private static string[] Mutate(string pattern, RegexOptions options = RegexOptions.None) =>
        [.. RegexPatternMutations.Mutate(pattern, options).Select(m => $"{m.Descriptor.Id["regex.".Length..]}: {m.Pattern} | {m.Description}")];

    [Fact]
    public void Every_mutator_is_described() =>
        Assert.Equal(
            [
                "regex.anchor-removal | regex | remove an anchor (^, $, \\b, ...)",
                "regex.quantifier-removal | regex | remove a quantifier (a+ → a)",
                "regex.quantifier-to-lazy | regex | greedy quantifier → lazy (a+ → a+?)",
                "regex.quantifier-quantity | regex | change a quantifier's bounds (a{1,3} → a{2,3}, a+ → a{2,})",
                "regex.class-negation | regex | [abc] ↔ [^abc]",
                "regex.class-child-removal | regex | remove one member of a character class ([abc] → [bc])",
                "regex.class-to-any | regex | [abc] → [\\w\\W]",
                "regex.class-range | regex | narrow or widen a range ([a-z] → [b-z])",
                "regex.shorthand-negation | regex | \\d ↔ \\D, \\w ↔ \\W, \\s ↔ \\S",
                "regex.shorthand-to-any | regex | \\d → [\\d\\D]",
                "regex.shorthand-nullification | regex | \\d → d",
                "regex.unicode-negation | regex | \\p{L} ↔ \\P{L}",
                "regex.group-to-noncapturing | regex | (a) → (?:a)",
                "regex.lookaround-negation | regex | (?=a) ↔ (?!a), (?<=a) ↔ (?<!a)",
            ],
            RegexPatternMutations.Descriptors.Select(d => $"{d.Id} | {d.Group} | {d.Description}"));

    [Fact]
    public void Anchors_are_removed()
    {
        Assert.Equal(
            [
                """anchor-removal: a$ | removed anchor "^" at 0""",
                """anchor-removal: ^a | removed anchor "$" at 2""",
            ],
            Mutate("^a$"));
        Assert.Equal(
            [
                """anchor-removal: a\z\Zb\bc\B\G | removed anchor "\A" at 0""",
                """anchor-removal: \Aa\Zb\bc\B\G | removed anchor "\z" at 3""",
                """anchor-removal: \Aa\zb\bc\B\G | removed anchor "\Z" at 5""",
                """anchor-removal: \Aa\z\Zbc\B\G | removed anchor "\b" at 8""",
                """anchor-removal: \Aa\z\Zb\bc\G | removed anchor "\B" at 11""",
                """anchor-removal: \Aa\z\Zb\bc\B | removed anchor "\G" at 13""",
            ],
            Mutate(@"\Aa\z\Zb\bc\B\G"));
        Assert.Equal(["""anchor-removal: $ | removed anchor "^" at 0""", """anchor-removal: ^ | removed anchor "$" at 1"""], Mutate("^$"));
    }

    [Fact]
    public void Quantifiers_are_removed_made_lazy_and_get_neighbouring_bounds()
    {
        Assert.Equal(
            [
                """quantifier-removal: a | removed quantifier "?" from "a" at 1""",
                """quantifier-to-lazy: a?? | "?" made lazy at 1""",
                """quantifier-quantity: a{1,1} | "?" → "{1,1}" at 1""",
                """quantifier-quantity: a{0,0} | "?" → "{0,0}" at 1""",
                """quantifier-quantity: a{0,2} | "?" → "{0,2}" at 1""",
            ],
            Mutate("a?"));
        Assert.Equal(
            [
                """quantifier-removal: a | removed quantifier "+" from "a" at 1""",
                """quantifier-to-lazy: a+? | "+" made lazy at 1""",
                """quantifier-quantity: a{0,} | "+" → "{0,}" at 1""",
                """quantifier-quantity: a{2,} | "+" → "{2,}" at 1""",
            ],
            Mutate("a+"));
        Assert.Equal(
            [
                """quantifier-removal: a|b | removed quantifier "*" from "b" at 3""",
                """quantifier-to-lazy: a|b*? | "*" made lazy at 3""",
                """quantifier-quantity: a|b{1,} | "*" → "{1,}" at 3""",
            ],
            Mutate("a|b*"));
        Assert.Equal(
            [
                """quantifier-removal: abc{2,}? | removed quantifier "+" from "b" at 2""",
                """quantifier-to-lazy: ab+?c{2,}? | "+" made lazy at 2""",
                """quantifier-quantity: ab{0,}c{2,}? | "+" → "{0,}" at 2""",
                """quantifier-quantity: ab{2,}c{2,}? | "+" → "{2,}" at 2""",
                """quantifier-removal: ab+c | removed quantifier "{2,}?" from "c" at 4""",
                """quantifier-quantity: ab+c{1,}? | "{2,}?" → "{1,}" at 4""",
                """quantifier-quantity: ab+c{3,}? | "{2,}?" → "{3,}" at 4""",
            ],
            Mutate("ab+c{2,}?"));
        Assert.Equal(
            [
                """quantifier-removal: a | removed quantifier "{0,0}" from "a" at 1""",
                """quantifier-to-lazy: a{0,0}? | "{0,0}" made lazy at 1""",
                """quantifier-quantity: a{0,1} | "{0,0}" → "{0,1}" at 1""",
            ],
            Mutate("a{0,0}"));
        Assert.Equal(
            [
                """quantifier-removal: a | removed quantifier "{0,}" from "a" at 1""",
                """quantifier-to-lazy: a{0,}? | "{0,}" made lazy at 1""",
                """quantifier-quantity: a{1,} | "{0,}" → "{1,}" at 1""",
            ],
            Mutate("a{0,}"));
        Assert.Equal(
            [
                """quantifier-removal: a | removed quantifier "{12,345}" from "a" at 1""",
                """quantifier-to-lazy: a{12,345}? | "{12,345}" made lazy at 1""",
                """quantifier-quantity: a{11,345} | "{12,345}" → "{11,345}" at 1""",
                """quantifier-quantity: a{13,345} | "{12,345}" → "{13,345}" at 1""",
                """quantifier-quantity: a{12,344} | "{12,345}" → "{12,344}" at 1""",
                """quantifier-quantity: a{12,346} | "{12,345}" → "{12,346}" at 1""",
            ],
            Mutate("a{12,345}"));
    }

    [Fact]
    public void An_exact_count_keeps_its_bounds()
    {
        Assert.Equal(
            [
                """quantifier-removal: a | removed quantifier "{3}" from "a" at 1""",
                """quantifier-to-lazy: a{3}? | "{3}" made lazy at 1""",
            ],
            Mutate("a{3}"));
        Assert.Equal(
            [
                """quantifier-removal: ab | removed quantifier "{3}?" from "a" at 1""",
            ],
            Mutate("a{3}?b"));
    }

    [Fact]
    public void Character_classes_are_negated_widened_and_lose_each_member()
    {
        Assert.Equal(
            [
                """class-negation: [^ab] | "[ab]" negated at 0""",
                """class-child-removal: [b] | removed "a" from "[ab]" at 0""",
                """class-child-removal: [a] | removed "b" from "[ab]" at 0""",
                """class-to-any: [\w\W] | "[ab]" → "[\w\W]" at 0""",
            ],
            Mutate("[ab]"));
        Assert.Equal(
            [
                """class-negation: [ab] | "[^ab]" negated at 0""",
                """class-child-removal: [^b] | removed "a" from "[^ab]" at 0""",
                """class-child-removal: [^a] | removed "b" from "[^ab]" at 0""",
                """class-to-any: [\w\W] | "[^ab]" → "[\w\W]" at 0""",
            ],
            Mutate("[^ab]"));
        Assert.Equal(
            [
                """class-negation: [^a] | "[a]" negated at 0""",
                """class-to-any: [\w\W] | "[a]" → "[\w\W]" at 0""",
            ],
            Mutate("[a]"));
        Assert.Equal(
            [
                """class-negation: [^]a] | "[]a]" negated at 0""",
                """class-child-removal: [a] | removed "]" from "[]a]" at 0""",
                """class-child-removal: []] | removed "a" from "[]a]" at 0""",
                """class-to-any: [\w\W] | "[]a]" → "[\w\W]" at 0""",
            ],
            Mutate("[]a]"));
        Assert.Equal(
            [
                """class-negation: []a] | "[^]a]" negated at 0""",
                """class-child-removal: [^a] | removed "]" from "[^]a]" at 0""",
                """class-child-removal: [^]] | removed "a" from "[^]a]" at 0""",
                """class-to-any: [\w\W] | "[^]a]" → "[\w\W]" at 0""",
            ],
            Mutate("[^]a]"));
        Assert.Equal(
            [
                """class-negation: [^a-] | "[a-]" negated at 0""",
                """class-child-removal: [-] | removed "a" from "[a-]" at 0""",
                """class-child-removal: [a] | removed "-" from "[a-]" at 0""",
                """class-to-any: [\w\W] | "[a-]" → "[\w\W]" at 0""",
            ],
            Mutate("[a-]"));
        Assert.Equal(
            [
                """class-negation: [^a\-z] | "[a\-z]" negated at 0""",
                """class-child-removal: [\-z] | removed "a" from "[a\-z]" at 0""",
                """class-child-removal: [az] | removed "\-" from "[a\-z]" at 0""",
                """class-child-removal: [a\-] | removed "z" from "[a\-z]" at 0""",
                """class-to-any: [\w\W] | "[a\-z]" → "[\w\W]" at 0""",
            ],
            Mutate(@"[a\-z]"));
        Assert.Equal(
            [
                """class-negation: [^a\b] | "[a\b]" negated at 0""",
                """class-child-removal: [\b] | removed "a" from "[a\b]" at 0""",
                """class-child-removal: [a] | removed "\b" from "[a\b]" at 0""",
                """class-to-any: [\w\W] | "[a\b]" → "[\w\W]" at 0""",
            ],
            Mutate(@"[a\b]"));
        Assert.Equal(
            [
                """class-negation: [^ab][cd] | "[ab]" negated at 0""",
                """class-child-removal: [b][cd] | removed "a" from "[ab]" at 0""",
                """class-child-removal: [a][cd] | removed "b" from "[ab]" at 0""",
                """class-to-any: [\w\W][cd] | "[ab]" → "[\w\W]" at 0""",
                """class-negation: [ab][^cd] | "[cd]" negated at 4""",
                """class-child-removal: [ab][d] | removed "c" from "[cd]" at 4""",
                """class-child-removal: [ab][c] | removed "d" from "[cd]" at 4""",
                """class-to-any: [ab][\w\W] | "[cd]" → "[\w\W]" at 4""",
            ],
            Mutate("[ab][cd]"));
    }

    [Fact]
    public void Each_end_of_a_range_moves_by_one_letter_or_digit()
    {
        Assert.Equal(
            [
                """class-range: [a-b] | range "a-c" → "a-b" at 1""",
                """class-range: [b-c] | range "a-c" → "b-c" at 1""",
                """class-range: [a-d] | range "a-c" → "a-d" at 1""",
                """class-negation: [^a-c] | "[a-c]" negated at 0""",
                """class-to-any: [\w\W] | "[a-c]" → "[\w\W]" at 0""",
            ],
            Mutate("[a-c]"));
        Assert.Equal(
            [
                """class-range: [a-b] | range "a-a" → "a-b" at 1""",
                """class-negation: [^a-a] | "[a-a]" negated at 0""",
                """class-to-any: [\w\W] | "[a-a]" → "[\w\W]" at 0""",
            ],
            Mutate("[a-a]"));
        Assert.Equal(
            [
                """class-range: [a-a] | range "a-b" → "a-a" at 1""",
                """class-range: [b-b] | range "a-b" → "b-b" at 1""",
                """class-range: [a-c] | range "a-b" → "a-c" at 1""",
                """class-negation: [^a-b] | "[a-b]" negated at 0""",
                """class-to-any: [\w\W] | "[a-b]" → "[\w\W]" at 0""",
            ],
            Mutate("[a-b]"));
        Assert.Equal(
            [
                """class-range: []-b] | range "]-a" → "]-b" at 1""",
                """class-negation: [^]-a] | "[]-a]" negated at 0""",
                """class-to-any: [\w\W] | "[]-a]" → "[\w\W]" at 0""",
            ],
            Mutate("[]-a]"));
        Assert.Equal(
            [
                """class-negation: [^!-~] | "[!-~]" negated at 0""",
                """class-to-any: [\w\W] | "[!-~]" → "[\w\W]" at 0""",
            ],
            Mutate("[!-~]"));
        Assert.Equal(
            [
                """class-negation: [^a-\x7A] | "[a-\x7A]" negated at 0""",
                """class-to-any: [\w\W] | "[a-\x7A]" → "[\w\W]" at 0""",
            ],
            Mutate(@"[a-\x7A]"));
        Assert.Equal(
            [
                """class-negation: [^\x41-Z] | "[\x41-Z]" negated at 0""",
                """class-child-removal: [-Z] | removed "\x41" from "[\x41-Z]" at 0""",
                """class-child-removal: [\x41Z] | removed "-" from "[\x41-Z]" at 0""",
                """class-child-removal: [\x41-] | removed "Z" from "[\x41-Z]" at 0""",
                """class-to-any: [\w\W] | "[\x41-Z]" → "[\w\W]" at 0""",
            ],
            Mutate(@"[\x41-Z]"));
        Assert.Equal(
            [
                """class-range: [a-b\d] | range "a-c" → "a-b" at 1""",
                """class-range: [b-c\d] | range "a-c" → "b-c" at 1""",
                """class-range: [a-d\d] | range "a-c" → "a-d" at 1""",
                """shorthand-negation: [a-c\D] | "\d" → "\D" at 4""",
                """shorthand-nullification: [a-cd] | "\d" → "d" at 4""",
                """class-negation: [^a-c\d] | "[a-c\d]" negated at 0""",
                """class-child-removal: [\d] | removed "a-c" from "[a-c\d]" at 0""",
                """class-child-removal: [a-c] | removed "\d" from "[a-c\d]" at 0""",
                """class-to-any: [\w\W] | "[a-c\d]" → "[\w\W]" at 0""",
            ],
            Mutate(@"[a-c\d]"));
    }

    [Fact]
    public void A_subtracted_class_is_mutated_inside_the_outer_one()
    {
        Assert.Equal(
            [
                """class-range: [a-y-[aeiou]] | range "a-z" → "a-y" at 1""",
                """class-range: [b-z-[aeiou]] | range "a-z" → "b-z" at 1""",
                """class-negation: [a-z-[^aeiou]] | "[aeiou]" negated at 5""",
                """class-child-removal: [a-z-[eiou]] | removed "a" from "[aeiou]" at 5""",
                """class-child-removal: [a-z-[aiou]] | removed "e" from "[aeiou]" at 5""",
                """class-child-removal: [a-z-[aeou]] | removed "i" from "[aeiou]" at 5""",
                """class-child-removal: [a-z-[aeiu]] | removed "o" from "[aeiou]" at 5""",
                """class-child-removal: [a-z-[aeio]] | removed "u" from "[aeiou]" at 5""",
                """class-to-any: [a-z-[\w\W]] | "[aeiou]" → "[\w\W]" at 5""",
                """class-negation: [^a-z-[aeiou]] | "[a-z-[aeiou]]" negated at 0""",
                """class-to-any: [\w\W] | "[a-z-[aeiou]]" → "[\w\W]" at 0""",
            ],
            Mutate("[a-z-[aeiou]]"));
        Assert.Equal(
            [
                """class-negation: [a-[^b]] | "[b]" negated at 3""",
                """class-to-any: [a-[\w\W]] | "[b]" → "[\w\W]" at 3""",
                """class-negation: [^a-[b]] | "[a-[b]]" negated at 0""",
                """class-to-any: [\w\W] | "[a-[b]]" → "[\w\W]" at 0""",
            ],
            Mutate("[a-[b]]"));
    }

    [Fact]
    public void Any_character_written_as_a_class_is_not_widened_to_itself()
    {
        Assert.Equal(
            [
                """shorthand-negation: [\W\W] | "\w" → "\W" at 1""",
                """shorthand-nullification: [w\W] | "\w" → "w" at 1""",
                """shorthand-negation: [\w\w] | "\W" → "\w" at 3""",
                """shorthand-nullification: [\wW] | "\W" → "W" at 3""",
                """class-negation: [^\w\W] | "[\w\W]" negated at 0""",
                """class-child-removal: [\W] | removed "\w" from "[\w\W]" at 0""",
                """class-child-removal: [\w] | removed "\W" from "[\w\W]" at 0""",
            ],
            Mutate(@"[\w\W]"));
        Assert.Equal(
            [
                """shorthand-negation: [\w\w] | "\W" → "\w" at 1""",
                """shorthand-nullification: [W\w] | "\W" → "W" at 1""",
                """shorthand-negation: [\W\W] | "\w" → "\W" at 3""",
                """shorthand-nullification: [\Ww] | "\w" → "w" at 3""",
                """class-negation: [^\W\w] | "[\W\w]" negated at 0""",
                """class-child-removal: [\w] | removed "\W" from "[\W\w]" at 0""",
                """class-child-removal: [\W] | removed "\w" from "[\W\w]" at 0""",
            ],
            Mutate(@"[\W\w]"));
    }

    [Fact]
    public void Shorthands_are_negated_widened_and_taken_literally()
    {
        Assert.Equal(
            [
                """shorthand-negation: \D | "\d" → "\D" at 0""",
                """shorthand-nullification: d | "\d" → "d" at 0""",
                """shorthand-to-any: [\d\D] | "\d" → "[\d\D]" at 0""",
            ],
            Mutate(@"\d"));
        Assert.Equal(
            [
                """shorthand-negation: \d | "\D" → "\d" at 0""",
                """shorthand-nullification: D | "\D" → "D" at 0""",
                """shorthand-to-any: [\D\d] | "\D" → "[\D\d]" at 0""",
            ],
            Mutate(@"\D"));
        Assert.Equal(
            [
                """shorthand-negation: \W | "\w" → "\W" at 0""",
                """shorthand-nullification: w | "\w" → "w" at 0""",
                """shorthand-to-any: [\w\W] | "\w" → "[\w\W]" at 0""",
            ],
            Mutate(@"\w"));
        Assert.Equal(
            [
                """shorthand-negation: \w | "\W" → "\w" at 0""",
                """shorthand-nullification: W | "\W" → "W" at 0""",
                """shorthand-to-any: [\W\w] | "\W" → "[\W\w]" at 0""",
            ],
            Mutate(@"\W"));
        Assert.Equal(
            [
                """shorthand-negation: \S | "\s" → "\S" at 0""",
                """shorthand-nullification: s | "\s" → "s" at 0""",
                """shorthand-to-any: [\s\S] | "\s" → "[\s\S]" at 0""",
            ],
            Mutate(@"\s"));
        Assert.Equal(
            [
                """shorthand-negation: \s | "\S" → "\s" at 0""",
                """shorthand-nullification: S | "\S" → "S" at 0""",
                """shorthand-to-any: [\S\s] | "\S" → "[\S\s]" at 0""",
            ],
            Mutate(@"\S"));
    }

    [Fact]
    public void Unicode_categories_are_negated()
    {
        Assert.Equal(
            [
                """unicode-negation: \P{L}+ | "\p{L}" → "\P{L}" at 0""",
                """quantifier-removal: \p{L} | removed quantifier "+" from "\p{L}" at 5""",
                """quantifier-to-lazy: \p{L}+? | "+" made lazy at 5""",
                """quantifier-quantity: \p{L}{0,} | "+" → "{0,}" at 5""",
                """quantifier-quantity: \p{L}{2,} | "+" → "{2,}" at 5""",
            ],
            Mutate(@"\p{L}+"));
        Assert.Equal(
            [
                """unicode-negation: \p{Lu} | "\P{Lu}" → "\p{Lu}" at 0""",
            ],
            Mutate(@"\P{Lu}"));
    }

    [Fact]
    public void Capturing_groups_become_non_capturing()
    {
        Assert.Equal(
            [
                """group-to-noncapturing: (?:a)(b)+ | capturing group at 0 made non-capturing""",
                """group-to-noncapturing: (a)(?:b)+ | capturing group at 3 made non-capturing""",
                """quantifier-removal: (a)(b) | removed quantifier "+" from "(b)" at 6""",
                """quantifier-to-lazy: (a)(b)+? | "+" made lazy at 6""",
                """quantifier-quantity: (a)(b){0,} | "+" → "{0,}" at 6""",
                """quantifier-quantity: (a)(b){2,} | "+" → "{2,}" at 6""",
            ],
            Mutate("(a)(b)+"));
        Assert.Equal(
            [
                """group-to-noncapturing: (?:a|b)+ | capturing group at 0 made non-capturing""",
                """quantifier-removal: (a|b) | removed quantifier "+" from "(a|b)" at 5""",
                """quantifier-to-lazy: (a|b)+? | "+" made lazy at 5""",
                """quantifier-quantity: (a|b){0,} | "+" → "{0,}" at 5""",
                """quantifier-quantity: (a|b){2,} | "+" → "{2,}" at 5""",
            ],
            Mutate("(a|b)+"));
    }

    [Fact]
    public void Lookarounds_are_negated()
    {
        Assert.Equal(
            [
                """lookaround-negation: (?!a)(?!b) | lookahead "(?=" negated at 0""",
                """lookaround-negation: (?=a)(?=b) | lookahead "(?!" negated at 5""",
            ],
            Mutate("(?=a)(?!b)"));
        Assert.Equal(
            [
                """lookaround-negation: (?<!a)(?<!b) | lookbehind "(?<=" negated at 0""",
                """lookaround-negation: (?<=a)(?<=b) | lookbehind "(?<!" negated at 6""",
            ],
            Mutate("(?<=a)(?<!b)"));
        Assert.Equal(
            [
                """lookaround-negation: (?!a)+ | lookahead "(?=" negated at 0""",
                """quantifier-removal: (?=a) | removed quantifier "+" from "(?=a)" at 5""",
                """quantifier-to-lazy: (?=a)+? | "+" made lazy at 5""",
                """quantifier-quantity: (?=a){0,} | "+" → "{0,}" at 5""",
                """quantifier-quantity: (?=a){2,} | "+" → "{2,}" at 5""",
            ],
            Mutate("(?=a)+"));
    }

    [Theory]
    [InlineData("", @"\p{L}")]
    [InlineData("", "(?:b)")]
    [InlineData("", "(?>b)")]
    [InlineData("", "(?<n>b)")]
    [InlineData("", "(?'n'b)")]
    [InlineData("", "(?i-n:b)")]
    [InlineData("(?i)", "b")]
    [InlineData("(?:a(?i-n)b)", "c")]
    [InlineData("a", "[b]")]
    [InlineData("a", @"\d")]
    [InlineData(@"\.", "5")]
    [InlineData("", @"\012")]
    [InlineData("", @"\x41")]
    [InlineData("", @"\u0041")]
    [InlineData("", @"\cA")]
    [InlineData("", @"\.")]
    [InlineData("(?:a)(?<n>b)", @"\k<n>")]
    [InlineData("(?:a)(?'n'b)", @"\k'n'")]
    [InlineData("(?<1>b)", @"\1")]
    [InlineData("(?<12>b)", @"\12")]
    [InlineData("(?<90>b)", @"\90")]
    [InlineData(@"(?<20>b)", @"\20")]
    [InlineData("a(?#not (quantified+)", "b")]
    public void A_quantifier_applies_to_the_whole_atom_before_it(string before, string atom)
    {
        int at = before.Length + atom.Length;
        string pattern = before + atom;

        // Named groups and options are left as they are, so the quantifier's mutations are all there is.
        Assert.Equal(
            [
                $"quantifier-removal: {pattern} | removed quantifier \"+\" from \"{atom}\" at {at}",
                $"quantifier-to-lazy: {pattern}+? | \"+\" made lazy at {at}",
                $"quantifier-quantity: {pattern}{{0,}} | \"+\" → \"{{0,}}\" at {at}",
                $"quantifier-quantity: {pattern}{{2,}} | \"+\" → \"{{2,}}\" at {at}",
            ],
            Mutate(pattern + "+").Where(m => m.StartsWith("quantifier-", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("a{b")]
    [InlineData("a{,3}")]
    [InlineData("a{1,2,3}")]
    [InlineData("a{x}")]
    [InlineData("a{1,x}")]
    [InlineData("a{1x}")]
    public void Braces_that_hold_no_count_are_text(string pattern) => Assert.Empty(Mutate(pattern));

    [Fact]
    public void A_brace_before_a_quantifier_is_text() =>
        Assert.Equal(
            [
                """quantifier-removal: a{b | removed quantifier "{2}" from "b" at 3""",
                """quantifier-to-lazy: a{b{2}? | "{2}" made lazy at 3""",
            ],
            Mutate("a{b{2}"));

    [Theory]
    [InlineData(@"\b+a")]
    [InlineData("a(?#comment)+")]
    public void Anchors_and_comments_have_no_quantifier_mutations(string pattern)
    {
        _ = new Regex(pattern); // .NET accepts it
        Assert.Empty(Mutate(pattern));
    }

    [Fact]
    public void A_dash_before_a_bracket_at_the_start_of_a_class_subtracts_nothing() =>
        Assert.Equal(
            [
                """class-negation: [^-[b] | "[-[b]" negated at 0""",
                """class-child-removal: [[b] | removed "-" from "[-[b]" at 0""",
                """class-child-removal: [-b] | removed "[" from "[-[b]" at 0""",
                """class-child-removal: [-[] | removed "b" from "[-[b]" at 0""",
                """class-to-any: [\w\W] | "[-[b]" → "[\w\W]" at 0""",
            ],
            Mutate("[-[b]"));

    [Fact]
    public void Edits_land_where_the_construct_is()
    {
        Assert.Equal(["""unicode-negation: ab\P{L} | "\p{L}" → "\P{L}" at 2"""], Mutate(@"ab\p{L}"));
        Assert.Equal(
            [
                """class-range: xyz[a-d] | range "b-d" → "a-d" at 4""",
                """class-range: xyz[b-c] | range "b-d" → "b-c" at 4""",
                """class-range: xyz[c-d] | range "b-d" → "c-d" at 4""",
                """class-range: xyz[b-e] | range "b-d" → "b-e" at 4""",
            ],
            Mutate("xyz[b-d]").Where(m => m.StartsWith("class-range", StringComparison.Ordinal)));
    }

    [Fact]
    public void An_escaped_end_of_a_range_does_not_move() =>
        Assert.Equal(
            [
                """class-negation: [^A-\x5A] | "[A-\x5A]" negated at 0""",
                """class-to-any: [\w\W] | "[A-\x5A]" → "[\w\W]" at 0""",
            ],
            Mutate(@"[A-\x5A]"));

    [Fact]
    public void ECMAScript_takes_unknown_escapes_as_text() =>
        Assert.Equal(
            [
                """class-negation: [^\k] | "[\k]" negated at 0""",
                """class-to-any: [\w\W] | "[\k]" → "[\w\W]" at 0""",
            ],
            Mutate(@"[\k]", RegexOptions.ECMAScript));

    [Theory]
    [InlineData("(a")] // not a pattern
    [InlineData("a+[^")] // nor this, and .NET fails on it with an IndexOutOfRangeException
    [InlineData("(?x)a+ # comment")]
    [InlineData("(?x:a+)")]
    [InlineData("(?(a)b|c)+")]
    [InlineData("(?I)a+")]
    public void Constructs_the_parser_does_not_follow_give_nothing(string pattern) => Assert.Empty(Mutate(pattern));

    // With ECMAScript, .NET takes "[^]" for a whole class and "\k<" without a '>' for text, and this parser does not.
    // Whatever follows then does not fit: the pattern gives no mutations rather than wrong ones or an exception.
    [Theory]
    [InlineData(@"a+\k<b")]
    [InlineData(@"a+\k'b")]
    [InlineData("a+[^]")]
    [InlineData("a+[^](])")]
    [InlineData("a+[^]a-[b]c]")]
    [InlineData(@"a+(\k<)>")]
    [InlineData(@"a+\k<[>)]")]
    [InlineData(@"a+\k<[>(]")]
    [InlineData(@"a+\k<[>(?]")]
    [InlineData(@"a+\k<[>(?i]")]
    [InlineData(@"a+\k<[>(?#]")]
    [InlineData(@"a+\k<[>(?<]")]
    [InlineData(@"a+\k<[>(?']")]
    [InlineData(@"a+\k<[>[]")]
    [InlineData(@"a+\k<[>[]-")]
    public void A_pattern_NET_reads_in_another_way_gives_nothing(string pattern)
    {
        _ = new Regex(pattern, RegexOptions.ECMAScript); // .NET accepts it
        Assert.Empty(Mutate(pattern, RegexOptions.ECMAScript));
    }

    [Fact]
    public void Free_spacing_patterns_are_left_alone() => Assert.Empty(Mutate("a+", RegexOptions.IgnorePatternWhitespace));
}

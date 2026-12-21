using System.Globalization;
using System.Text.RegularExpressions;
using MutateNet.Core;

namespace MutateNet.CSharp.Mutators;

/// <summary>
/// Mutations of a .NET regular expression pattern: anchors, quantifiers, character classes, shorthands (<c>\d</c>),
/// Unicode categories, capture groups and lookarounds, the same set as Stryker.NET's regex mutators. Each one is a text
/// edit of the pattern, so everything it does not touch stays as written; a result that does not parse is dropped.
/// </summary>
internal static class RegexPatternMutations
{
    public static readonly MutatorDescriptor AnchorRemoval = new("regex.anchor-removal", "regex", "remove an anchor (^, $, \\b, ...)");
    public static readonly MutatorDescriptor QuantifierRemoval = new("regex.quantifier-removal", "regex", "remove a quantifier (a+ → a)");
    public static readonly MutatorDescriptor QuantifierToLazy = new("regex.quantifier-to-lazy", "regex", "greedy quantifier → lazy (a+ → a+?)");
    public static readonly MutatorDescriptor QuantifierQuantity = new("regex.quantifier-quantity", "regex", "change a quantifier's bounds (a{1,3} → a{2,3}, a+ → a{2,})");
    public static readonly MutatorDescriptor ClassNegation = new("regex.class-negation", "regex", "[abc] ↔ [^abc]");
    public static readonly MutatorDescriptor ClassChildRemoval = new("regex.class-child-removal", "regex", "remove one member of a character class ([abc] → [bc])");
    public static readonly MutatorDescriptor ClassToAny = new("regex.class-to-any", "regex", "[abc] → [\\w\\W]");
    public static readonly MutatorDescriptor ClassRange = new("regex.class-range", "regex", "narrow or widen a range ([a-z] → [b-z])");
    public static readonly MutatorDescriptor ShorthandNegation = new("regex.shorthand-negation", "regex", "\\d ↔ \\D, \\w ↔ \\W, \\s ↔ \\S");
    public static readonly MutatorDescriptor ShorthandToAny = new("regex.shorthand-to-any", "regex", "\\d → [\\d\\D]");
    public static readonly MutatorDescriptor ShorthandNullification = new("regex.shorthand-nullification", "regex", "\\d → d");
    public static readonly MutatorDescriptor UnicodeNegation = new("regex.unicode-negation", "regex", "\\p{L} ↔ \\P{L}");
    public static readonly MutatorDescriptor GroupToNonCapturing = new("regex.group-to-noncapturing", "regex", "(a) → (?:a)");
    public static readonly MutatorDescriptor LookaroundNegation = new("regex.lookaround-negation", "regex", "(?=a) ↔ (?!a), (?<=a) ↔ (?<!a)");

    public static IReadOnlyList<MutatorDescriptor> Descriptors { get; } =
    [
        AnchorRemoval, QuantifierRemoval, QuantifierToLazy, QuantifierQuantity, ClassNegation, ClassChildRemoval, ClassToAny,
        ClassRange, ShorthandNegation, ShorthandToAny, ShorthandNullification, UnicodeNegation, GroupToNonCapturing,
        LookaroundNegation,
    ];

    /// <summary>One mutated pattern.</summary>
    public readonly record struct Mutation(string Pattern, MutatorDescriptor Descriptor, string Description);

    private readonly record struct Edit(int Start, int Length, string Text, MutatorDescriptor Descriptor, string Description);

    /// <summary>
    /// Every mutation of <paramref name="pattern"/> that still parses with <paramref name="options"/>. Patterns the
    /// parser does not follow (free-spacing mode, conditionals) give none.
    /// </summary>
    public static List<Mutation> Mutate(string pattern, RegexOptions options)
    {
        var result = new List<Mutation>();
        if (pattern.Length == 0 || (options & RegexOptions.IgnorePatternWhitespace) != 0 || !Parses(pattern, options))
        {
            return result;
        }

        List<Edit>? edits = new Parser(pattern).Parse();
        if (edits is null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal) { pattern };
        foreach (Edit edit in edits)
        {
            string mutated = string.Concat(pattern.AsSpan(0, edit.Start), edit.Text, pattern.AsSpan(edit.Start + edit.Length));
            if (seen.Add(mutated) && Parses(mutated, options))
            {
                result.Add(new Mutation(mutated, edit.Descriptor, edit.Description));
            }
        }

        return result;
    }

    private static bool Parses(string pattern, RegexOptions options)
    {
        try
        {
            _ = new Regex(pattern, options & ~RegexOptions.Compiled, TimeSpan.FromSeconds(1));
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>A single pass over the pattern that records edits as it recognizes each construct.</summary>
    private sealed class Parser(string pattern)
    {
        private readonly List<Edit> _edits = [];
        private int _position;

        public List<Edit>? Parse()
        {
            try
            {
                ParseSequence(topLevel: true);
                return _position == pattern.Length ? _edits : null;
            }
            catch (NotSupportedException)
            {
                return null;
            }
        }

        private char Current => pattern[_position];

        private bool At(string text) => string.CompareOrdinal(pattern, _position, text, 0, text.Length) == 0;

        private void Add(int start, int length, string text, MutatorDescriptor descriptor, string description) =>
            _edits.Add(new Edit(start, length, text, descriptor, description));

        private string Slice(int start, int length) => pattern.Substring(start, length);

        /// <summary>Parses alternatives until the end of the pattern or the ')' that closes the current group.</summary>
        private void ParseSequence(bool topLevel)
        {
            while (_position < pattern.Length)
            {
                char c = Current;
                if (c == ')')
                {
                    if (topLevel)
                    {
                        throw new NotSupportedException();
                    }

                    return;
                }

                if (c == '|')
                {
                    _position++;
                    continue;
                }

                if (c is '^' or '$')
                {
                    Add(_position, 1, "", AnchorRemoval, $"removed anchor \"{c}\" at {_position}");
                    _position++;
                    continue;
                }

                int start = _position;
                if (!ParseAtom())
                {
                    continue; // an anchor or a comment: nothing to quantify
                }

                ParseQuantifier(start);
            }
        }

        /// <summary>Parses one atom; false when it cannot take a quantifier.</summary>
        private bool ParseAtom()
        {
            char c = Current;
            switch (c)
            {
                case '\\':
                    return ParseEscape(inClass: false);
                case '[':
                    ParseClass();
                    return true;
                case '(':
                    return ParseGroup();
                default:
                    _position++;
                    return true;
            }
        }

        private bool ParseGroup()
        {
            int start = _position;
            _position++; // (
            if (_position < pattern.Length && Current == '?')
            {
                _position++;
                if (_position >= pattern.Length)
                {
                    throw new NotSupportedException();
                }

                if (Current == '#')
                {
                    int end = pattern.IndexOf(')', _position);
                    if (end < 0)
                    {
                        throw new NotSupportedException();
                    }

                    _position = end + 1;
                    return false;
                }

                if (Current == '(')
                {
                    throw new NotSupportedException(); // (?(condition)yes|no)
                }

                if (Current is '=' or '!')
                {
                    Add(_position, 1, Current == '=' ? "!" : "=", LookaroundNegation, $"lookahead \"(?{Current}\" negated at {start}");
                    _position++;
                }
                else if (At("<=") || At("<!"))
                {
                    char marker = pattern[_position + 1];
                    Add(_position + 1, 1, marker == '=' ? "!" : "=", LookaroundNegation, $"lookbehind \"(?<{marker}\" negated at {start}");
                    _position += 2;
                }
                else if (Current is '<' or '\'')
                {
                    char close = Current == '<' ? '>' : '\'';
                    int end = pattern.IndexOf(close, _position + 1);
                    if (end < 0)
                    {
                        throw new NotSupportedException();
                    }

                    _position = end + 1; // named group: its name is how the code reads it, so it stays
                }
                else if (Current is ':' or '>')
                {
                    _position++;
                }
                else
                {
                    // Inline options: (?imnsx-imnsx) or (?imnsx-imnsx:...). Free-spacing mode changes how the rest parses.
                    int optionsStart = _position;
                    while (_position < pattern.Length && "imnsx-".Contains(Current, StringComparison.Ordinal))
                    {
                        _position++;
                    }

                    if (_position >= pattern.Length || pattern.AsSpan(optionsStart, _position - optionsStart).Contains('x'))
                    {
                        throw new NotSupportedException();
                    }

                    if (Current == ')')
                    {
                        _position++;
                        return false;
                    }

                    if (Current != ':')
                    {
                        throw new NotSupportedException();
                    }

                    _position++;
                }
            }
            else
            {
                Add(start, 1, "(?:", GroupToNonCapturing, $"capturing group at {start} made non-capturing");
            }

            ParseSequence(topLevel: false);
            if (_position >= pattern.Length)
            {
                throw new NotSupportedException();
            }

            _position++; // )
            return true;
        }

        /// <summary>Parses an escape; false for the anchors (\A, \z, \Z, \b, \B, \G).</summary>
        private bool ParseEscape(bool inClass)
        {
            int start = _position;
            _position++;
            if (_position >= pattern.Length)
            {
                throw new NotSupportedException();
            }

            char c = Current;
            _position++;
            switch (c)
            {
                case 'A' or 'z' or 'Z' or 'b' or 'B' or 'G' when !inClass:
                    Add(start, 2, "", AnchorRemoval, $"removed anchor \"\\{c}\" at {start}");
                    return false;
                case 'd' or 'D' or 'w' or 'W' or 's' or 'S':
                    char flipped = char.IsLower(c) ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c);
                    Add(start, 2, "\\" + flipped, ShorthandNegation, $"\"\\{c}\" → \"\\{flipped}\" at {start}");
                    Add(start, 2, c.ToString(), ShorthandNullification, $"\"\\{c}\" → \"{c}\" at {start}");
                    if (!inClass)
                    {
                        Add(start, 2, $"[\\{c}\\{flipped}]", ShorthandToAny, $"\"\\{c}\" → \"[\\{c}\\{flipped}]\" at {start}");
                    }

                    return true;
                case 'p' or 'P':
                    int end = _position < pattern.Length && Current == '{' ? pattern.IndexOf('}', _position) : -1;
                    if (end < 0)
                    {
                        throw new NotSupportedException();
                    }

                    _position = end + 1;
                    string negated = (c == 'p' ? "\\P" : "\\p") + Slice(start + 2, end + 1 - (start + 2));
                    Add(start, end + 1 - start, negated, UnicodeNegation, $"\"{Slice(start, end + 1 - start)}\" → \"{negated}\" at {start}");
                    return true;
                case 'k' when _position < pattern.Length && Current is '<' or '\'':
                    int close = pattern.IndexOf(Current == '<' ? '>' : '\'', _position + 1);
                    if (close < 0)
                    {
                        throw new NotSupportedException();
                    }

                    _position = close + 1;
                    return true;
                case 'x':
                    _position += 2;
                    return true;
                case 'u':
                    _position += 4;
                    return true;
                case 'c':
                    _position += 1;
                    return true;
                case >= '0' and <= '9':
                    while (_position < pattern.Length && char.IsAsciiDigit(Current))
                    {
                        _position++;
                    }

                    return true;
                default:
                    return true;
            }
        }

        private void ParseClass()
        {
            int start = _position;
            _position++; // [
            bool negated = _position < pattern.Length && Current == '^';
            if (negated)
            {
                _position++;
            }

            var children = new List<(int Start, int Length)>();
            bool first = true;
            while (true)
            {
                if (_position >= pattern.Length)
                {
                    throw new NotSupportedException();
                }

                if (Current == ']' && !first)
                {
                    break;
                }

                if (Current == '-' && _position + 1 < pattern.Length && pattern[_position + 1] == '[' && !first)
                {
                    // Subtraction: [a-z-[aeiou]]. It is kept as it is; only the outer class is mutated.
                    _position++;
                    ParseClass();
                    if (_position >= pattern.Length || Current != ']')
                    {
                        throw new NotSupportedException();
                    }

                    break;
                }

                first = false;
                int itemStart = _position;
                bool single = ParseClassCharacter(out char low);
                if (single && _position + 1 < pattern.Length && Current == '-' && pattern[_position + 1] is not ']' and not '[')
                {
                    int highStart = _position + 1;
                    _position++;
                    bool highSingle = ParseClassCharacter(out char high);
                    if (highSingle)
                    {
                        AddRangeEdits(itemStart, low, highStart, high);
                    }
                }

                children.Add((itemStart, _position - itemStart));
            }

            _position++; // ]
            int length = _position - start;
            string text = Slice(start, length);
            Add(start + 1, negated ? 1 : 0, negated ? "" : "^", ClassNegation, $"\"{text}\" negated at {start}");
            if (children.Count > 1)
            {
                foreach ((int childStart, int childLength) in children)
                {
                    Add(childStart, childLength, "", ClassChildRemoval, $"removed \"{Slice(childStart, childLength)}\" from \"{text}\" at {start}");
                }
            }

            if (text is not (@"[\w\W]" or @"[\W\w]"))
            {
                Add(start, length, @"[\w\W]", ClassToAny, $"\"{text}\" → \"[\\w\\W]\" at {start}");
            }
        }

        /// <summary>Parses one class member; true (with its character) when it is a single literal character.</summary>
        private bool ParseClassCharacter(out char value)
        {
            value = Current;
            if (Current != '\\')
            {
                _position++;
                return true;
            }

            // Escapes (\d, \-, \x41, ...) are kept out of range edits, which change one character of text.
            ParseEscape(inClass: true);
            return false;
        }

        /// <summary>a-z → b-z, a-y, ... like Stryker.NET: each end moves by one, as long as the range stays valid.</summary>
        private void AddRangeEdits(int lowStart, char low, int highStart, char high)
        {
            foreach (int offset in (int[])[-1, 1])
            {
                char newLow = (char)(low + offset);
                if (newLow <= high && char.IsLetterOrDigit(newLow))
                {
                    Add(lowStart, 1, newLow.ToString(), ClassRange, $"range \"{low}-{high}\" → \"{newLow}-{high}\" at {lowStart}");
                }

                char newHigh = (char)(high + offset);
                if (low <= newHigh && char.IsLetterOrDigit(newHigh))
                {
                    Add(highStart, 1, newHigh.ToString(), ClassRange, $"range \"{low}-{high}\" → \"{low}-{newHigh}\" at {lowStart}");
                }
            }
        }

        private void ParseQuantifier(int atomStart)
        {
            if (_position >= pattern.Length)
            {
                return;
            }

            int start = _position;
            char c = Current;
            int? min = null, max = null;
            bool bounded = false;
            switch (c)
            {
                case '*':
                    min = 0;
                    _position++;
                    break;
                case '+':
                    min = 1;
                    _position++;
                    break;
                case '?':
                    min = 0;
                    max = 1;
                    _position++;
                    break;
                case '{':
                    Match match = Regex.Match(pattern[_position..], @"^\{(\d+)(,(\d*))?\}");
                    if (!match.Success)
                    {
                        return; // a literal '{'
                    }

                    bounded = true;
                    min = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                    max = !match.Groups[2].Success ? min : match.Groups[3].Length > 0 ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : null;
                    _position += match.Length;
                    break;
                default:
                    return;
            }

            int quantifierLength = _position - start;
            bool lazy = _position < pattern.Length && Current == '?';
            if (lazy)
            {
                _position++;
            }

            string quantifier = Slice(start, _position - start);
            string atom = Slice(atomStart, start - atomStart);
            Add(start, _position - start, "", QuantifierRemoval, $"removed quantifier \"{quantifier}\" from \"{atom}\" at {start}");
            if (!lazy)
            {
                Add(_position, 0, "?", QuantifierToLazy, $"\"{quantifier}\" made lazy at {start}");
            }

            // {n} has one count: its neighbours would change what it means, not its bounds.
            if (bounded && !quantifier.Contains(',', StringComparison.Ordinal))
            {
                return;
            }

            int low = min!.Value;
            var variants = new List<(int Low, int? High)>();
            if (max is null)
            {
                if (low > 0)
                {
                    variants.Add((low - 1, null));
                }

                variants.Add((low + 1, null));
            }
            else
            {
                int high = max.Value;
                foreach ((int l, int h) in (ReadOnlySpan<(int, int)>)[(low - 1, high), (low + 1, high), (low, high - 1), (low, high + 1)])
                {
                    if (l >= 0 && h >= 0 && l <= h)
                    {
                        variants.Add((l, h));
                    }
                }
            }

            foreach ((int l, int? h) in variants)
            {
                string text = h is null ? $"{{{l},}}" : $"{{{l},{h}}}";
                Add(start, quantifierLength, text, QuantifierQuantity, $"\"{quantifier}\" → \"{text}\" at {start}");
            }
        }
    }
}

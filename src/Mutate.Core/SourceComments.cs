namespace MutateNet.Core;

/// <summary>What a <see cref="SourceComment"/> was written as.</summary>
internal enum SourceCommentKind
{
    /// <summary>A comment.</summary>
    Comment,

    /// <summary>C#'s <c>#region</c>, whose name is the text.</summary>
    Region,

    /// <summary>C#'s <c>#endregion</c>.</summary>
    EndRegion,
}

/// <summary>A comment in a source file, without the characters that start and end it. Lines are 1-based.</summary>
internal readonly record struct SourceComment(SourceCommentKind Kind, int StartLine, int EndLine, string Text);

/// <summary>
/// Finds the comments of a source file. It knows of each language only what a text can hide a comment's start in: strings, their
/// holes, character literals and regular expressions.
/// </summary>
internal sealed class SourceComments
{
    private enum Language
    {
        CSharp,
        Razor,
        FSharp,
        JavaScript,
        Java,
        Kotlin, // and Scala
        Go,
        Rust,
        C,
        Php,
        Python,
        Assembly,
        Nasm,
    }

    private static readonly Dictionary<string, Language> s_languages = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = Language.CSharp, [".razor"] = Language.Razor, [".cshtml"] = Language.Razor,
        [".fs"] = Language.FSharp,
        [".js"] = Language.JavaScript, [".jsx"] = Language.JavaScript, [".mjs"] = Language.JavaScript, [".cjs"] = Language.JavaScript,
        [".ts"] = Language.JavaScript, [".tsx"] = Language.JavaScript, [".mts"] = Language.JavaScript, [".cts"] = Language.JavaScript,
        [".java"] = Language.Java, [".groovy"] = Language.Java, [".kt"] = Language.Kotlin, [".kts"] = Language.Kotlin, [".scala"] = Language.Kotlin,
        [".go"] = Language.Go, [".rs"] = Language.Rust,
        [".c"] = Language.C, [".cc"] = Language.C, [".cpp"] = Language.C, [".cxx"] = Language.C, [".h"] = Language.C, [".hh"] = Language.C, [".hpp"] = Language.C, [".hxx"] = Language.C,
        [".c++"] = Language.C, [".h++"] = Language.C, [".inl"] = Language.C, [".ipp"] = Language.C, [".tpp"] = Language.C,
        [".php"] = Language.Php, [".py"] = Language.Python,
        [".s"] = Language.Assembly, [".sx"] = Language.Assembly, [".asm"] = Language.Nasm, [".nasm"] = Language.Nasm,
    };

    private readonly string _text;
    private readonly Language _language;
    private readonly List<SourceComment> _found = [];
    private readonly List<int> _lineStarts = [0];
    private int _at;

    private SourceComments(string text, Language language)
    {
        (_text, _language) = (text, language);
        for (int end = text.IndexOf('\n', StringComparison.Ordinal); end >= 0; end = text.IndexOf('\n', end + 1))
        {
            _lineStarts.Add(end + 1);
        }
    }

    /// <summary>The comments of a file, by its extension; none when the language is not known.</summary>
    public static IReadOnlyList<SourceComment> Read(string path, string text)
    {
        if (!s_languages.TryGetValue(Path.GetExtension(path), out Language language))
        {
            return [];
        }

        var reader = new SourceComments(text, language);
        switch (language)
        {
            case Language.Razor:
                reader.Markup();
                break;
            case Language.Php:
                reader.PhpPage();
                break;
            default:
                reader.Code(inHole: false);
                break;
        }

        return reader._found;
    }

    private bool At(string value) => string.CompareOrdinal(_text, _at, value, 0, value.Length) == 0;

    private char Next(int by = 1) => _at + by < _text.Length ? _text[_at + by] : '\0';

    private int LineAt(int offset) => _lineStarts.BinarySearch(offset) is >= 0 and var exact ? exact + 1 : ~_lineStarts.BinarySearch(offset);

    private void Add(SourceCommentKind kind, int start, int from, int to) =>
        _found.Add(new(kind, LineAt(start), LineAt(Math.Max(from, to)), _text[from..Math.Max(from, to)]));

    private int IndexOf(string value, int from) =>
        _text.IndexOf(value, Math.Min(from, _text.Length), StringComparison.Ordinal) is >= 0 and var found ? found : _text.Length;

    private int LineEnd(int from)
    {
        int end = IndexOf("\n", from);
        return end > from && _text[end - 1] == '\r' ? end - 1 : end;
    }

    private bool StartsLine()
    {
        int i = _at - 1;
        while (i >= 0 && _text[i] is ' ' or '\t')
        {
            i--;
        }

        return i < 0 || _text[i] == '\n';
    }

    // ---- Markup around code ----

    /// <summary>Razor: <c>@* *@</c> anywhere, <c>//</c> at the start of a line, and all of C# in <c>@code</c>, <c>@functions</c> and <c>@{ }</c>.</summary>
    private void Markup()
    {
        while (_at < _text.Length)
        {
            if (At("@*"))
            {
                Block(2, "*@");
            }
            else if (At("//") && StartsLine())
            {
                Line(2);
            }
            else if (_text[_at] == '@' && CodeBlock() is var open and > 0)
            {
                _at = open + 1;
                Code(inHole: true);
                _at++;
            }
            else
            {
                _at++;
            }
        }
    }

    /// <summary>The offset of the brace of <c>@code {</c>, <c>@functions {</c> or <c>@{</c>; 0 when none starts here.</summary>
    private int CodeBlock()
    {
        int i = _at + 1;
        foreach (string word in (string[])["code", "functions"])
        {
            if (string.CompareOrdinal(_text, i, word, 0, word.Length) == 0)
            {
                i += word.Length;
                while (i < _text.Length && char.IsWhiteSpace(_text[i]))
                {
                    i++;
                }

                break;
            }
        }

        return i < _text.Length && _text[i] == '{' ? i : 0;
    }

    private void PhpPage()
    {
        while (_at < _text.Length)
        {
            _at = Math.Min(_text.Length, IndexOf("<?", _at) + 2);
            Code(inHole: false);
        }
    }

    // ---- Code ----

    /// <summary>Reads code up to the end, or in a hole of a string (or a block of Razor) up to the brace that ends it.</summary>
    private void Code(bool inHole)
    {
        int depth = 0;
        char before = '\0'; // the last character that is no space and in no comment
        while (_at < _text.Length)
        {
            char c = _text[_at];
            if (inHole && c == '{')
            {
                depth++;
            }
            else if (inHole && c == '}' && depth-- == 0)
            {
                return;
            }

            if (_language == Language.Php && At("?>"))
            {
                _at += 2;
                return;
            }

            if (Comment())
            {
                continue;
            }

            (int start, int found) = (_at, _found.Count);
            if (String(before))
            {
                before = '"';
                continue;
            }

            _at = start + 1;
            _found.RemoveRange(found, _found.Count - found); // read in the holes of what turned out to be no string
            if (!char.IsWhiteSpace(c))
            {
                before = c;
            }
        }
    }

    private bool Comment()
    {
        switch (_language)
        {
            case Language.Python:
                return _text[_at] == '#' && Line(1);

            case Language.Php when _text[_at] == '#' && Next() != '[':
                return Line(1);

            case Language.FSharp when At("(*") && Next(2) != ')':
                return Nested("(*", "*)");

            case Language.Razor when At("@*"):
                return Block(2, "*@");

            case Language.CSharp or Language.Razor when _text[_at] == '#' && StartsLine():
                return Directive();

            case Language.Assembly or Language.Nasm:
                // What starts a comment differs per assembler and processor, and # is also in front of a number.
                int length = At("//") ? 2 : _text[_at] is '#' or ';' ? 1 : 0;
                return (length > 0 && SuppressionComments.IsControl(_text[(_at + length)..LineEnd(_at)]) && Line(length)) || (At("/*") && Block(2, "*/"));
        }

        return (At("//") && Line(2)) || (At("/*") && (_language is Language.Rust or Language.Kotlin ? Nested("/*", "*/") : _language != Language.FSharp && Block(2, "*/")));
    }

    private bool Line(int opening)
    {
        int end = LineEnd(_at);
        if (_language == Language.Php)
        {
            end = Math.Min(end, IndexOf("?>", _at));
        }

        Add(SourceCommentKind.Comment, _at, _at + opening, end);
        _at = end;
        return true;
    }

    private bool Block(int opening, string closing)
    {
        int end = IndexOf(closing, _at + opening);
        Add(SourceCommentKind.Comment, _at, _at + opening, end);
        _at = Math.Min(_text.Length, end + closing.Length);
        return true;
    }

    private bool Nested(string opening, string closing)
    {
        int start = _at;
        int depth = 0;
        do
        {
            bool opens = At(opening);
            depth += opens ? 1 : At(closing) ? -1 : 0;
            _at += opens || At(closing) ? 2 : 1;
        }
        while (depth > 0 && _at < _text.Length);

        Add(SourceCommentKind.Comment, start, start + 2, depth > 0 ? _text.Length : _at - 2);
        return true;
    }

    private bool Directive()
    {
        int end = LineEnd(_at);
        string text = _text[(_at + 1)..end];
        string trimmed = text.TrimStart();
        int name = _at + 1 + text.Length - trimmed.Length;
        if (trimmed.StartsWith("region", StringComparison.Ordinal))
        {
            Add(SourceCommentKind.Region, _at, name + "region".Length, end);
        }
        else if (trimmed.StartsWith("endregion", StringComparison.Ordinal))
        {
            Add(SourceCommentKind.EndRegion, _at, end, end);
        }
        else
        {
            return false; // #if and #pragma can have a comment behind them
        }

        _at = end;
        return true;
    }

    // ---- Strings ----

    /// <summary>Goes past a string, character or regular expression that starts here; false when none does.</summary>
    private bool String(char before)
    {
        char c = _text[_at];
        switch (_language)
        {
            case Language.CSharp or Language.Razor or Language.FSharp:
                return DotnetString() || (c == '\'' && Character());

            case Language.JavaScript:
                return c switch
                {
                    '"' or '\'' => Quoted(c, lines: false),
                    '`' => Template(),
                    '/' => !(char.IsLetterOrDigit(before) || before is '_' or '$' or ')' or ']' or '}' or '"' or '<') && Regex(),
                    _ => false,
                };

            case Language.Java:
                return At("\"\"\"") ? Long("\"\"\"") : c == '"' ? Quoted(c, lines: false) : c == '\'' && Character();

            case Language.Kotlin:
                return At("\"\"\"") ? Past(IndexOf("\"\"\"", _at + 3) + 3) : c == '"' ? Quoted(c, lines: false) : c == '\'' && Character();

            case Language.Go:
                return c == '`' ? Past(IndexOf("`", _at + 1) + 1) : c == '"' ? Quoted(c, lines: false) : c == '\'' && Character();

            case Language.Rust:
                return (c == 'r' && !IsWord(_at - 1, exceptB: true) && RawRust()) || (c == '"' ? Quoted(c, lines: true) : c == '\'' && Character());

            case Language.C:
                return (c == 'R' && Next() == '"' && RawCpp()) || (c == '"' ? Quoted(c, lines: false) : c == '\'' && Character());

            case Language.Php:
                return c is '"' or '\'' or '`' ? Quoted(c, lines: true) : At("<<<") && Heredoc();

            case Language.Python:
                return c is '"' or '\'' && PythonString(c);

            case Language.Assembly:
                return c == '"' ? Quoted(c, lines: false) : c == '\'' && Character();

            default: // NASM
                return c is '"' or '\'' or '`' && Quoted(c, lines: false);
        }
    }

    private bool IsWord(int at, bool exceptB = false) =>
        at >= 0 && (char.IsLetterOrDigit(_text[at]) || _text[at] == '_') && !(exceptB && _text[at] is 'b' or 'c' && !IsWord(at - 1));

    private bool Past(int end)
    {
        _at = Math.Min(_text.Length, end);
        return true;
    }

    /// <summary>
    /// A string with backslash escapes. One that may not span lines and does not end on its own is none: an apostrophe in the text of
    /// JSX or of an #error.
    /// </summary>
    private bool Quoted(char quote, bool lines)
    {
        for (int i = _at + 1; i < _text.Length; i++)
        {
            char c = _text[i];
            if (c == '\\')
            {
                i += i + 2 < _text.Length && _text[i + 1] == '\r' ? 2 : 1;
            }
            else if (c == quote)
            {
                return Past(i + 1);
            }
            else if (c == '\n' && !lines)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>A string between two longer marks, with backslash escapes.</summary>
    private bool Long(string mark)
    {
        for (_at += mark.Length; _at < _text.Length && !At(mark); _at++)
        {
            if (_text[_at] == '\\')
            {
                _at++;
            }
        }

        return Past(_at + mark.Length);
    }

    /// <summary><c>'a'</c> or <c>'\n'</c>; not the apostrophe of a type parameter or a lifetime.</summary>
    private bool Character()
    {
        if (Next() == '\\')
        {
            int end = _text.IndexOf('\'', Math.Min(_text.Length, _at + 3));
            return end >= 0 && end < _at + 14 && Past(end + 1);
        }

        return Next(2) == '\'' ? Past(_at + 3) : char.IsHighSurrogate(Next()) && Next(3) == '\'' && Past(_at + 4);
    }

    /// <summary>The strings of C# and F#: plain, verbatim, raw, and each of them with holes.</summary>
    private bool DotnetString()
    {
        int i = _at;
        int dollars = 0;
        bool verbatim = false;
        for (; i < _text.Length && _text[i] is '$' or '@'; i++)
        {
            dollars += _text[i] == '$' ? 1 : 0;
            verbatim |= _text[i] == '@';
        }

        int quotes = 0;
        while (i + quotes < _text.Length && _text[i + quotes] == '"')
        {
            quotes++;
        }

        if (quotes == 0)
        {
            return false;
        }

        if (quotes >= 3 && !verbatim)
        {
            // F# has no longer marks than three.
            int mark = _language == Language.FSharp ? 3 : quotes;
            Raw(i + mark, new string('"', mark), dollars);
            return true;
        }

        if (quotes >= 2 && !(verbatim && quotes > 2))
        {
            return Past(i + 2);
        }

        for (_at = i + 1; _at < _text.Length; _at++)
        {
            char c = _text[_at];
            if (c == '"' && verbatim && Next() == '"')
            {
                _at++;
            }
            else if (c == '"')
            {
                return Past(_at + 1);
            }
            else if (c == '\\' && !verbatim)
            {
                _at++;
            }
            else if (c == '\n' && !verbatim && _language != Language.FSharp)
            {
                return false;
            }
            else if (c == '{' && dollars > 0)
            {
                Hole(1);
            }
        }

        return true;
    }

    private void Raw(int from, string mark, int dollars)
    {
        for (_at = from; _at < _text.Length; _at++)
        {
            if (At(mark))
            {
                _at += mark.Length;
                while (_at < _text.Length && _text[_at] == '"')
                {
                    _at++; // quotes in front of the mark belong to the text
                }

                return;
            }

            if (_text[_at] == '{' && dollars > 0)
            {
                Hole(dollars);
            }
        }
    }

    /// <summary>Reads the code in a hole that starts with <paramref name="braces"/> braces, or goes past braces that are text; ends on the last one.</summary>
    private void Hole(int braces)
    {
        int run = 0;
        while (Next(run) == '{')
        {
            run++;
        }

        run++;
        _at += run;
        if (run < braces || (braces == 1 && run % 2 == 0))
        {
            _at--;
            return;
        }

        Code(inHole: true);
        _at += braces - 1;
    }

    private bool Template()
    {
        for (_at++; _at < _text.Length; _at++)
        {
            char c = _text[_at];
            if (c == '\\')
            {
                _at++;
            }
            else if (c == '`')
            {
                return Past(_at + 1);
            }
            else if (c == '$' && Next() == '{')
            {
                _at += 2;
                Code(inHole: true);
            }
        }

        return true;
    }

    private bool Regex()
    {
        bool inSet = false;
        for (int i = _at + 1; i < _text.Length && _text[i] != '\n'; i++)
        {
            switch (_text[i])
            {
                case '\\':
                    i++;
                    break;
                case '[':
                    inSet = true;
                    break;
                case ']':
                    inSet = false;
                    break;
                case '/' when !inSet:
                    return Past(i + 1);
            }
        }

        return false;
    }

    private bool RawRust()
    {
        int hashes = 0;
        while (Next(1 + hashes) == '#')
        {
            hashes++;
        }

        if (Next(1 + hashes) != '"')
        {
            return false;
        }

        string mark = "\"" + new string('#', hashes);
        return Past(IndexOf(mark, _at + hashes + 2) + mark.Length);
    }

    private bool RawCpp()
    {
        int open = IndexOf("(", _at);
        if (open > _at + 18)
        {
            return false; // a name of at most 16 characters stands in front of the parenthesis
        }

        string mark = $"){_text[(_at + 2)..open]}\"";
        return Past(IndexOf(mark, open) + mark.Length);
    }

    private bool Heredoc()
    {
        int end = LineEnd(_at);
        string name = _text[(_at + 3)..end].Trim().Trim('"', '\'');
        if (name.Length == 0 || !name.All(c => char.IsLetterOrDigit(c) || c == '_'))
        {
            return false;
        }

        while (end < _text.Length)
        {
            int start = IndexOf("\n", end) + 1;
            end = start >= _text.Length ? _text.Length : LineEnd(start);
            if (start < _text.Length && _text[start..end].TrimStart() is var line && line.StartsWith(name, StringComparison.Ordinal)
                && (line.Length == name.Length || !(char.IsLetterOrDigit(line[name.Length]) || line[name.Length] == '_')))
            {
                return Past(start + _text[start..end].Length - line.Length + name.Length);
            }
        }

        return Past(end);
    }

    private bool PythonString(char quote)
    {
        int prefix = _at - 1;
        bool holes = false;
        while (prefix >= 0 && char.IsAsciiLetter(_text[prefix]))
        {
            holes |= _text[prefix] is 'f' or 'F' or 't' or 'T';
            prefix--;
        }

        holes &= _at - prefix <= 3; // rf"..." has the longest prefix
        string mark = Next() == quote && Next(2) == quote ? new string(quote, 3) : quote.ToString();
        for (_at += mark.Length; _at < _text.Length; _at++)
        {
            char c = _text[_at];
            if (At(mark))
            {
                return Past(_at + mark.Length);
            }

            if (c == '\\')
            {
                _at++;
            }
            else if (c == '\n' && mark.Length == 1)
            {
                return false;
            }
            else if (c == '{' && holes)
            {
                Hole(1);
            }
        }

        return true;
    }
}

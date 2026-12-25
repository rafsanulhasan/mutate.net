namespace MutateNet.CSharp.Razor;

/// <summary>
/// Reads HTML that comes in pieces, with C# between them, and remembers where a piece ended: in text, in a tag, in a quoted
/// value, in a comment or in a script.
/// </summary>
internal sealed class HtmlState
{
    private bool _inTag;
    private char _quote;
    private bool _inComment;
    private string? _raw; // script or style, whose content is not HTML

    /// <summary>Starts over in text.</summary>
    public void Reset()
    {
        _inTag = false;
        _quote = '\0';
        _inComment = false;
        _raw = null;
    }

    /// <summary>
    /// The runs of text and the plain attributes that <paramref name="html"/> holds completely, with their places. A piece
    /// that starts or ends inside an attribute's value leaves that attribute out: its value has C# in it.
    /// </summary>
    public List<(bool IsText, int Start, int Length)> Read(string html)
    {
        var parts = new List<(bool IsText, int Start, int Length)>();
        int i = 0;
        while (i < html.Length)
        {
            if (_quote != '\0')
            {
                int close = html.IndexOf(_quote, i);
                if (close < 0)
                {
                    return parts;
                }

                _quote = '\0';
                i = close + 1;
            }
            else if (_inComment)
            {
                int close = html.IndexOf("-->", i, StringComparison.Ordinal);
                if (close < 0)
                {
                    return parts;
                }

                _inComment = false;
                i = close + 3;
            }
            else
            {
                i = _inTag ? ReadTag(html, i, parts) : ReadText(html, i, parts);
            }
        }

        return parts;
    }

    private int ReadText(string html, int start, List<(bool IsText, int Start, int Length)> parts)
    {
        int end = start;
        while (end < html.Length && !(html[end] == '<' && StartsTag(html, end)))
        {
            end++;
        }

        if (_raw is null)
        {
            string text = html[start..end];
            string trimmed = text.Trim();
            if (trimmed.Length > 0)
            {
                parts.Add((true, start + text.IndexOf(trimmed, StringComparison.Ordinal), trimmed.Length));
            }
        }

        if (end == html.Length)
        {
            return end;
        }

        if (string.CompareOrdinal(html, end, "<!--", 0, 4) == 0)
        {
            _inComment = true;
            return end + 4;
        }

        int name = end + 1;
        while (name < html.Length && !char.IsWhiteSpace(html[name]) && html[name] != '>' && (html[name] != '/' || name == end + 1))
        {
            name++;
        }

        string tag = html[(end + 1)..name].ToLowerInvariant();
        _raw = tag is "script" or "style" ? tag : null;
        _inTag = true;
        return name;
    }

    private bool StartsTag(string html, int at) => _raw is not null
        ? string.Compare(html, at + 1, "/" + _raw, 0, _raw.Length + 1, StringComparison.OrdinalIgnoreCase) == 0
        : at + 1 < html.Length && (char.IsAsciiLetter(html[at + 1]) || html[at + 1] is '/' or '!');

    private int ReadTag(string html, int i, List<(bool IsText, int Start, int Length)> parts)
    {
        if (html[i] == '>')
        {
            _inTag = false;
            return i + 1;
        }

        if (html[i] is '"' or '\'')
        {
            _quote = html[i];
            return i + 1;
        }

        if (char.IsWhiteSpace(html[i]) || html[i] is '/' or '=')
        {
            return i + 1;
        }

        int end = i;
        while (end < html.Length && !char.IsWhiteSpace(html[end]) && html[end] is not ('=' or '>' or '/' or '"' or '\''))
        {
            end++;
        }

        if (end < html.Length && html[end] == '=')
        {
            end++;
            if (end == html.Length)
            {
                return end; // name=@value
            }

            if (html[end] is '"' or '\'')
            {
                int close = html.IndexOf(html[end], end + 1);
                if (close < 0)
                {
                    _quote = html[end];
                    return html.Length;
                }

                end = close + 1;
            }
            else
            {
                while (end < html.Length && !char.IsWhiteSpace(html[end]) && html[end] != '>')
                {
                    end++;
                }
            }
        }

        if (i > 0 && char.IsWhiteSpace(html[i - 1]) && !IsDoctype(html, i))
        {
            parts.Add((false, i, end - i));
        }

        return end;
    }

    /// <summary>True for the words after <c>&lt;!DOCTYPE</c>.</summary>
    private static bool IsDoctype(string html, int at) =>
        html.LastIndexOf('<', at) is >= 0 and var open && open + 1 < html.Length && html[open + 1] == '!';
}

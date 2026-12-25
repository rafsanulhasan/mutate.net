using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MutateNet.Core;

public static partial class Toon
{
    /// <summary>
    /// Reads a TOON document, in the specification's strict mode with two spaces per level. Numbers keep the digits they
    /// are written with. Throws <see cref="FormatException"/>, with the line, for a document that is not valid TOON.
    /// </summary>
    public static JsonNode? Decode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new Decoder(text).Read();
    }

    /// <summary>A line with content, without its indentation. <paramref name="AfterBlank"/>: an empty line stands before it.</summary>
    private readonly record struct Line(int Number, int Depth, string Text, bool AfterBlank);

    /// <summary><c>key[3|]{id|name}: rest</c>. A <c>null</c> key: there is none, as before an array in a list.</summary>
    private sealed record Header(string? Key, string Count, bool Keyed, char Delimiter, List<Column>? Fields, string Rest);

    private sealed partial class Decoder
    {
        private readonly List<Line> _lines = [];
        private int _next;

        public Decoder(string text)
        {
            string[] raw = (text.StartsWith('\uFEFF') ? text[1..] : text).Split('\n');
            bool blank = false;
            for (int i = 0; i < raw.Length; i++)
            {
                string line = (raw[i].EndsWith('\r') ? raw[i][..^1] : raw[i]).TrimEnd(' ');
                string content = line.TrimStart(' ');
                if (content.StartsWith('#'))
                {
                    continue; // a comment
                }

                if (content.Length == 0)
                {
                    blank = true;
                    continue;
                }

                int spaces = line.Length - content.Length;
                if (content[0] == '\t')
                {
                    throw Error(i + 1, "indent with spaces, not tabs");
                }

                if (spaces % Indent.Length != 0)
                {
                    throw Error(i + 1, $"indent with a multiple of {Indent.Length} spaces");
                }

                _lines.Add(new Line(i + 1, spaces / Indent.Length, content, blank));
                blank = false;
            }
        }

        public JsonNode? Read()
        {
            if (_lines.Count == 0)
            {
                return new JsonObject();
            }

            Line first = _lines[0];
            if (first.Depth > 0)
            {
                throw Error(first.Number, "the first line must not be indented");
            }

            JsonNode? value;
            if (first.Text == "[]")
            {
                _next = 1;
                value = new JsonArray();
            }
            else if (first.Text[0] == '[' && IsHeader(first.Text))
            {
                _next = 1;
                value = ReadContent(ParseHeader(first.Text, first.Number), 0, first.Number);
            }
            else if (_lines.Count == 1 && Find(first.Text, ':') < 0)
            {
                return ParsePrimitive(first.Text, first.Number);
            }
            else
            {
                var map = new JsonObject();
                ReadFields(map, 0);
                return map;
            }

            return _next == _lines.Count ? value : throw Error(_lines[_next].Number, "there is content after the end of the document's value");
        }

        /// <summary>Reads the fields at a depth, up to the first line that stands less deep.</summary>
        private void ReadFields(JsonObject map, int depth)
        {
            while (_next < _lines.Count && _lines[_next].Depth >= depth)
            {
                Line line = _lines[_next++];
                if (line.Depth > depth)
                {
                    throw Error(line.Number, "this line is indented too far");
                }

                ReadField(map, line.Text, depth, line.Number);
            }
        }

        private void ReadField(JsonObject map, string text, int depth, int number)
        {
            string key;
            JsonNode? value;
            if (IsHeader(text))
            {
                Header header = ParseHeader(text, number);
                key = header.Key ?? throw Error(number, "an array needs a key here");
                CheckNew(map, key, number);
                value = ReadContent(header, depth, number);
            }
            else
            {
                int colon = Find(text, ':');
                if (colon < 0)
                {
                    throw Error(number, $"expected 'key: value', got '{text}'");
                }

                key = ParseKey(text[..colon].Trim(' '), number);
                CheckNew(map, key, number);
                string rest = text[(colon + 1)..].Trim(' ');
                if (rest.Length == 0)
                {
                    var nested = new JsonObject();
                    ReadFieldsBelow(nested, depth);
                    value = nested;
                }
                else
                {
                    value = rest == "[]" ? new JsonArray() : ParsePrimitive(rest, number);
                }
            }

            map.Add(key, value);
        }

        private void ReadFieldsBelow(JsonObject map, int depth)
        {
            if (_next < _lines.Count && _lines[_next].Depth > depth)
            {
                ReadFields(map, depth + 1);
            }
        }

        /// <summary>Reads what a header at a depth announces: the values behind it, or the lines one level deeper.</summary>
        private JsonNode ReadContent(Header header, int depth, int number)
        {
            int start = _next;
            JsonNode value;
            int count;
            if (header.Keyed)
            {
                var map = new JsonObject();
                while (_next < _lines.Count && _lines[_next].Depth == depth + 1)
                {
                    Line line = _lines[_next++];
                    int colon = Find(line.Text, ':');
                    if (colon < 0)
                    {
                        throw Error(line.Number, $"expected 'key: values', got '{line.Text}'");
                    }

                    string key = ParseKey(line.Text[..colon].Trim(' '), line.Number);
                    CheckNew(map, key, line.Number);
                    map.Add(key, ReadRow(line.Text[(colon + 1)..].Trim(' '), header, line.Number));
                }

                (value, count) = (map, map.Count);
            }
            else
            {
                var array = new JsonArray();
                if (header.Fields is not null)
                {
                    while (_next < _lines.Count && _lines[_next].Depth == depth + 1 && IsRow(_lines[_next].Text, header.Delimiter))
                    {
                        Line line = _lines[_next++];
                        array.Add((JsonNode)ReadRow(line.Text, header, line.Number));
                    }
                }
                else if (header.Rest.Length > 0)
                {
                    foreach (string cell in Split(header.Rest, header.Delimiter))
                    {
                        array.Add(ParsePrimitive(cell, number));
                    }
                }
                else
                {
                    while (_next < _lines.Count && _lines[_next].Depth == depth + 1 && (_lines[_next].Text == "-" || _lines[_next].Text.StartsWith("- ", StringComparison.Ordinal)))
                    {
                        array.Add(ReadItem(depth + 1));
                    }
                }

                (value, count) = (array, array.Count);
            }

            for (int i = start + 1; i < _next; i++)
            {
                if (_lines[i].AfterBlank)
                {
                    throw Error(_lines[i].Number - 1, "no empty lines between the items of a list or table");
                }
            }

            return header.Count == count.ToString(CultureInfo.InvariantCulture)
                ? value
                : throw Error(number, $"[{header.Count}] announces {header.Count} item(s), but there are {count}");
        }

        /// <summary>Reads a <c>- </c> item. The fields of an object stand one level deeper than its hyphen, the first one too.</summary>
        private JsonNode? ReadItem(int depth)
        {
            Line line = _lines[_next++];
            string text = line.Text[1..].TrimStart(' ');
            if (text.Length == 0)
            {
                return new JsonObject();
            }

            if (text == "[]")
            {
                return new JsonArray();
            }

            if (text[0] == '[' && IsHeader(text))
            {
                Header header = ParseHeader(text, line.Number);
                return header.Fields is null ? ReadContent(header, depth, line.Number) : throw Error(line.Number, "a table needs a key here");
            }

            if (Find(text, ':') < 0)
            {
                return ParsePrimitive(text, line.Number);
            }

            var map = new JsonObject();
            ReadField(map, text, depth + 1, line.Number);
            ReadFieldsBelow(map, depth);
            return map;
        }

        private static JsonObject ReadRow(string text, Header header, int number)
        {
            List<string> cells = text.Length == 0 ? [] : Split(text, header.Delimiter);
            int width = Width(header.Fields!);
            if (cells.Count != width)
            {
                throw Error(number, $"the table has {width} column(s), but this row has {cells.Count} value(s)");
            }

            int cell = 0;
            return Fill(header.Fields!);

            JsonObject Fill(List<Column> columns)
            {
                var map = new JsonObject();
                foreach (Column column in columns)
                {
                    map.Add(column.Name, column.Group is null ? ParsePrimitive(cells[cell++], number) : Fill(column.Group));
                }

                return map;
            }
        }

        private static int Width(List<Column> columns) => columns.Sum(c => c.Group is null ? 1 : Width(c.Group));

        /// <summary>A line at the depth of a table's rows is one unless a colon comes before the first delimiter.</summary>
        private static bool IsRow(string text, char delimiter)
        {
            int colon = Find(text, ':');
            int cut = Find(text, delimiter);
            return colon < 0 || (cut >= 0 && cut < colon);
        }

        private static bool IsHeader(string text)
        {
            int bracket = Find(text, '[');
            return bracket >= 0 && Find(text, ':') > bracket;
        }

        private static Header ParseHeader(string text, int number)
        {
            int bracket = Find(text, '[');
            string key = text[..bracket];
            if (key.EndsWith(' ') || key.EndsWith('\t'))
            {
                throw Error(number, "no space between a key and its [");
            }

            Match size = Size().Match(text, bracket);
            if (!size.Success)
            {
                throw Error(number, $"expected a number of items such as [3], got '{text[bracket..]}'");
            }

            bool keyed = size.Groups["keyed"].Success;
            char delimiter = size.Groups["delimiter"].Success ? size.Groups["delimiter"].Value[0] : ',';
            int position = bracket + size.Length;
            List<Column>? fields = null;
            if (position < text.Length && text[position] == '{')
            {
                fields = ParseFields(text, ref position, delimiter, number);
            }
            else if (keyed)
            {
                throw Error(number, "a table with keys needs its column names in { }");
            }

            if (position >= text.Length || text[position] != ':')
            {
                throw Error(number, $"expected ':' after '{text[..position]}'");
            }

            string rest = text[(position + 1)..].Trim(' ');
            return fields is null || rest.Length == 0
                ? new Header(bracket == 0 ? null : ParseKey(key, number), size.Groups["count"].Value, keyed, delimiter, fields, rest)
                : throw Error(number, "the rows of a table start on the next line");
        }

        /// <summary>Reads <c>{a,b{c,d}}</c> from its opening brace; <paramref name="position"/> ends behind the closing one.</summary>
        private static List<Column> ParseFields(string text, ref int position, char delimiter, int number)
        {
            var fields = new List<Column>();
            position++;
            while (true)
            {
                int start = position;
                while (position < text.Length && text[position] is not ('{' or '}' or ',' or '|' or '\t'))
                {
                    position = text[position] == '"' ? EndOfQuoted(text, position) : position + 1;
                }

                string name = text[start..Math.Min(position, text.Length)].TrimStart(' ');
                List<Column>? group = null;
                if (position < text.Length && text[position] == '{')
                {
                    if (name.EndsWith(' '))
                    {
                        throw Error(number, "no space between a column name and its {");
                    }

                    group = ParseFields(text, ref position, delimiter, number);
                    while (position < text.Length && text[position] == ' ')
                    {
                        position++;
                    }
                }

                name = name.TrimEnd(' ');
                if (name.Length == 0)
                {
                    throw Error(number, "a column name is missing");
                }

                string key = ParseKey(name, number);
                if (fields.Exists(f => f.Name == key))
                {
                    throw Error(number, $"the column '{key}' is there twice");
                }

                fields.Add(new Column(key, group));
                char end = position < text.Length ? text[position++] : '\0';
                if (end == '}')
                {
                    return fields;
                }

                if (end != delimiter)
                {
                    throw Error(number, "the list of column names is not valid");
                }
            }
        }

        private static List<string> Split(string text, char delimiter)
        {
            var cells = new List<string>();
            int start = 0;
            for (int cut; (cut = Find(text, delimiter, start)) >= 0; start = cut + 1)
            {
                cells.Add(text[start..cut].Trim(' '));
            }

            cells.Add(text[start..].Trim(' '));
            return cells;
        }

        /// <summary>The first place of a character outside quotes, or -1.</summary>
        private static int Find(string text, char wanted, int start = 0)
        {
            for (int i = start; i < text.Length;)
            {
                if (text[i] == wanted)
                {
                    return i;
                }

                i = text[i] == '"' ? EndOfQuoted(text, i) : i + 1;
            }

            return -1;
        }

        /// <summary>The place behind the closing quote, or the end of the text when there is none.</summary>
        private static int EndOfQuoted(string text, int start)
        {
            for (int i = start + 1; i < text.Length; i++)
            {
                if (text[i] == '"')
                {
                    return i + 1;
                }

                if (text[i] == '\\')
                {
                    i++;
                }
            }

            return text.Length;
        }

        private static string ParseKey(string token, int number) => token.StartsWith('"') ? Unquote(token, number) : token;

        private static JsonNode? ParsePrimitive(string token, int number) => token switch
        {
            "true" => JsonValue.Create(true),
            "false" => JsonValue.Create(false),
            "null" => null,
            _ when token.StartsWith('"') => JsonValue.Create(Unquote(token, number)),
            _ when JsonNumber().IsMatch(token) => JsonNode.Parse(token),
            _ => JsonValue.Create(token),
        };

        private static string Unquote(string token, int number)
        {
            var text = new StringBuilder(token.Length);
            for (int i = 1; i < token.Length; i++)
            {
                if (token[i] == '"')
                {
                    return i == token.Length - 1 ? text.ToString() : throw Error(number, $"there is text after the closing quote in {token}");
                }

                if (token[i] != '\\')
                {
                    text.Append(token[i]);
                    continue;
                }

                char escape = ++i < token.Length ? token[i] : '\0';
                if (escape == 'u'
                    && i + 4 < token.Length
                    && token.AsSpan(i + 1, 4).IndexOfAnyExcept(s_hexDigits) < 0
                    && (char)ushort.Parse(token.AsSpan(i + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture) is var code
                    && !char.IsSurrogate(code))
                {
                    text.Append(code);
                    i += 4;
                    continue;
                }

                text.Append(escape switch
                {
                    '\\' or '"' => escape,
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    _ => throw Error(number, $"\\{escape} is not a valid escape in {token} (write \\\\ for a backslash)"),
                });
            }

            throw Error(number, $"the closing quote is missing in {token}");
        }

        private static void CheckNew(JsonObject map, string key, int number)
        {
            if (map.ContainsKey(key))
            {
                throw Error(number, $"'{key}' is there twice");
            }
        }

        private static FormatException Error(int number, string message) =>
            new(string.Create(CultureInfo.InvariantCulture, $"line {number}: {message}."));

        private static readonly System.Buffers.SearchValues<char> s_hexDigits = System.Buffers.SearchValues.Create("0123456789abcdefABCDEF");

        [GeneratedRegex(@"\G\[(?<count>0|[1-9][0-9]*)(?<keyed>:)?(?<delimiter>[\t|])?\]")]
        private static partial Regex Size();

        [GeneratedRegex(@"^-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?\z")]
        private static partial Regex JsonNumber();
    }
}

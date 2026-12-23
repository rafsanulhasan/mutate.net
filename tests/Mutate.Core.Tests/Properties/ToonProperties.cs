using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CsCheck;

namespace MutateNet.Core.Tests.Properties;

/// <summary>What the encoder writes, a reader that follows the specification turns back into the same data.</summary>
public sealed partial class ToonProperties
{
    private static readonly Gen<string> s_text = Gen.Frequency(
        (1, Gen.OneOf("", "true", "null", "-", "# x", "007", "-1.5e3", " a ", "[2]: x", "a: b", "- a", "😀", "\uFEFFa", "1.", "+3")),
        (3, Gen.Char["ab0-.:,\"\\[]{} \n\t\u0001é"].Array[0, 6].Select(c => new string(c))));

    private static readonly Gen<string> s_key = Gen.OneOf(Gen.OneOf("a", "b", "c", "id", "x.y", "_z"), s_text);

    private static readonly Gen<string> s_primitive = Gen.OneOf(
        s_text.Select(t => JsonSerializer.Serialize(t)),
        Gen.OneOf("null", "true", "false", "0", "-0", "1e21", "1e22", "0.000001", "1.50e-7", "-120e-1"),
        Gen.Int[-1000, 1000].Select(i => i.ToString(CultureInfo.InvariantCulture)),
        Gen.Double[-1e9, 1e9].Select(d => JsonSerializer.Serialize(d)));

    private static string Object(IEnumerable<(string Key, string Value)> fields) =>
        "{" + string.Join(',', fields.DistinctBy(f => f.Key).Select(f => JsonSerializer.Serialize(f.Key) + ":" + f.Value)) + "}";

    /// <summary>JSON text; tables (uniform objects) come up often.</summary>
    private static readonly Gen<string> s_json = Gen.Recursive<string>((depth, inner) =>
    {
        if (depth > 3)
        {
            return s_primitive;
        }

        Gen<string[]> keys = s_key.Array[1, 3];
        Gen<string[]> rows = keys.SelectMany(names => s_primitive.Array[names.Length].Select(values => Object(names.Zip(values))).Array[1, 3]);
        return Gen.Frequency(
            (3, s_primitive),
            (2, inner.Array[0, 3].Select(items => $"[{string.Join(',', items)}]")),
            (3, Gen.Select(s_key, inner).Array[0, 3].Select(Object)),
            (1, rows.Select(items => $"[{string.Join(',', items)}]")),
            (1, Gen.Select(rows, s_key.Array[3], (items, names) => Object(names.Zip(items)))));
    });

    [Fact]
    public void Toon_reads_back_as_the_json_it_was_made_from() =>
        s_json.Sample(
            json =>
            {
                JsonNode? value = JsonNode.Parse(json);
                string toon = Toon.Encode(value);
                Assert.Equal(Canonical(value), Canonical(new Reader(toon).Read()));
            },
            iter: 3000);

    /// <summary>JSON text with every number as the double it stands for; the order of the fields counts.</summary>
    private static string Canonical(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject map => "{" + string.Join(',', map.Select(f => JsonSerializer.Serialize(f.Key) + ":" + Canonical(f.Value))) + "}",
        JsonArray array => "[" + string.Join(',', array.Select(Canonical)) + "]",
        _ when node.GetValueKind() == JsonValueKind.Number =>
            (double.Parse(node.ToJsonString(), CultureInfo.InvariantCulture) + 0.0).ToString("R", CultureInfo.InvariantCulture),
        _ => node.ToJsonString(),
    };

    /// <summary>Reads TOON with the default options (two spaces a level, commas between values).</summary>
    private sealed partial class Reader(string toon)
    {
        private readonly string[] _lines = toon.Split('\n');
        private int _next;

        /// <summary>What the specification reads as a number.</summary>
        [GeneratedRegex(@"^-?\d+(\.\d+)?([eE][+-]?\d+)?\z")]
        private static partial Regex Number();

        private sealed record Column(string Name, List<Column>? Group);

        public JsonNode? Read()
        {
            if (toon.Length == 0)
            {
                return new JsonObject();
            }

            if (toon == "[]")
            {
                return new JsonArray();
            }

            JsonNode? value;
            if (_lines[0][0] == '[')
            {
                _next++;
                value = ReadValue(_lines[0], 0);
            }
            else if (_lines.Length == 1 && !IsField(_lines[0]))
            {
                _next++;
                value = JsonValueOf(_lines[0]);
            }
            else
            {
                value = ReadFields(0);
            }

            Assert.Equal(_lines.Length, _next);
            return value;
        }

        private bool At(int depth) => _next < _lines.Length && Depth(_lines[_next]) == depth;

        private static int Depth(string line)
        {
            int spaces = line.Length - line.TrimStart(' ').Length;
            Assert.Equal(0, spaces % 2);
            return spaces / 2;
        }

        private JsonObject ReadFields(int depth, JsonObject? map = null)
        {
            map ??= [];
            while (At(depth))
            {
                AddField(map, _lines[_next++][(2 * depth)..], depth);
            }

            return map;
        }

        private void AddField(JsonObject map, string field, int depth)
        {
            int end = KeyEnd(field);
            map.Add(KeyOf(field[..end]), ReadValue(field[end..], depth));
        }

        /// <summary>What follows a key: ": value", ":" with fields below it, or the header of an array or table.</summary>
        private JsonNode? ReadValue(string text, int depth)
        {
            if (text == ":")
            {
                return ReadFields(depth + 1);
            }

            if (text[0] == ':')
            {
                return text == ": []" ? new JsonArray() : JsonValueOf(text[2..]);
            }

            int close = text.IndexOf(']', StringComparison.Ordinal);
            bool keyed = text[close - 1] == ':';
            int count = int.Parse(text[1..(keyed ? close - 1 : close)], CultureInfo.InvariantCulture);
            int position = close + 1;
            List<Column>? columns = text[position] == '{' ? ReadColumns(text, ref position) : null;
            Assert.Equal(':', text[position]);
            string rest = text[(position + 1)..];
            if (keyed)
            {
                var table = new JsonObject();
                for (int i = 0; i < count; i++)
                {
                    Assert.True(At(depth + 1));
                    string row = _lines[_next++][(2 * depth + 2)..];
                    int end = KeyEnd(row);
                    Assert.Equal(": ", row[end..(end + 2)]);
                    table.Add(KeyOf(row[..end]), ReadRow(row[(end + 2)..], columns!));
                }

                return table;
            }

            if (rest.Length > 0)
            {
                string[] values = Cells(rest[1..]);
                Assert.Equal(count, values.Length);
                return new JsonArray([.. values.Select(JsonValueOf)]);
            }

            var array = new JsonArray();
            for (int i = 0; i < count; i++)
            {
                Assert.True(At(depth + 1));
                string line = _lines[_next++][(2 * depth + 2)..];
                array.Add(columns is null ? ReadItem(line, depth + 1) : ReadRow(line, columns));
            }

            return array;
        }

        private JsonNode? ReadItem(string line, int depth)
        {
            if (line == "-")
            {
                return new JsonObject();
            }

            Assert.StartsWith("- ", line, StringComparison.Ordinal);
            string item = line[2..];
            if (item[0] == '[')
            {
                return ReadValue(item, depth);
            }

            if (!IsField(item))
            {
                return JsonValueOf(item);
            }

            var map = new JsonObject();
            AddField(map, item, depth + 1);
            return ReadFields(depth + 1, map);
        }

        private static JsonObject ReadRow(string row, List<Column> columns)
        {
            var cells = new Queue<string>(Cells(row));
            JsonObject result = Fill(columns);
            Assert.Empty(cells);
            return result;

            JsonObject Fill(List<Column> group)
            {
                var map = new JsonObject();
                foreach (Column column in group)
                {
                    map.Add(column.Name, column.Group is null ? JsonValueOf(cells.Dequeue()) : Fill(column.Group));
                }

                return map;
            }
        }

        private static List<Column> ReadColumns(string text, ref int position)
        {
            var columns = new List<Column>();
            do
            {
                position++; // { or ,
                int end = position + KeyEnd(text[position..]);
                string name = KeyOf(text[position..end]);
                position = end;
                columns.Add(new Column(name, text[position] == '{' ? ReadColumns(text, ref position) : null));
            }
            while (text[position] == ',');
            Assert.Equal('}', text[position++]);
            return columns;
        }

        /// <summary>Whether a line starts with a key: a value that holds a colon or a bracket is quoted.</summary>
        private static bool IsField(string text)
        {
            int end = KeyEnd(text);
            return end < text.Length && text[end] is ':' or '[';
        }

        private static int KeyEnd(string text)
        {
            if (text[0] == '"')
            {
                return QuoteEnd(text, 0);
            }

            int end = text.IndexOfAny([':', '[', '{', '}', ',']);
            return end < 0 ? text.Length : end;
        }

        /// <summary>The index after the quote that closes the one at <paramref name="start"/>.</summary>
        private static int QuoteEnd(string text, int start)
        {
            int i = start + 1;
            while (text[i] != '"')
            {
                i += text[i] == '\\' ? 2 : 1;
            }

            return i + 1;
        }

        private static string[] Cells(string row)
        {
            var cells = new List<string>();
            int start = 0;
            for (int i = 0; i <= row.Length; i++)
            {
                if (i == row.Length || row[i] == ',')
                {
                    cells.Add(row[start..i]);
                    start = i + 1;
                }
                else if (row[i] == '"')
                {
                    i = QuoteEnd(row, i) - 1;
                }
            }

            return [.. cells];
        }

        private static string KeyOf(string text) => text[0] == '"' ? JsonSerializer.Deserialize<string>(text)! : text;

        /// <summary>A primitive: quoted text, a word or number of JSON, or else plain text.</summary>
        private static JsonNode? JsonValueOf(string text)
        {
            if (text[0] == '"' || text is "null" or "true" or "false")
            {
                return JsonNode.Parse(text);
            }

            return Number().IsMatch(text) ? JsonValue.Create(double.Parse(text, CultureInfo.InvariantCulture)) : JsonValue.Create(text);
        }
    }
}

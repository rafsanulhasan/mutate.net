using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MutateNet.Core;

/// <summary>
/// Encodes JSON data as TOON (Token-Oriented Object Notation, https://github.com/toon-format/spec), a compact,
/// line-based text form of JSON for language models: an array of uniform objects is written as one header with the
/// field names and one row per object. Follows version 4.4 of the specification with its default options (two
/// spaces per level, comma as the delimiter).
/// </summary>
public static class Toon
{
    /// <summary>The version of the TOON specification the encoder follows.</summary>
    public const string SpecVersion = "4.4";

    private const string Indent = "  ";

    /// <summary>
    /// The TOON document for <paramref name="value"/>, with <c>\n</c> line endings and no final newline, as the
    /// specification asks. Throws <see cref="ArgumentException"/> for a string with an unpaired surrogate, which
    /// TOON cannot represent.
    /// </summary>
    public static string Encode(JsonNode? value)
    {
        var lines = new List<string>();
        switch (value)
        {
            case JsonObject { Count: 0 }:
                break;
            case JsonObject map when Columns(map) is { } columns:
                WriteKeyedTable(lines, "", map, columns, 0);
                break;
            case JsonObject map:
                WriteFields(lines, map, 0);
                break;
            case JsonArray { Count: 0 }:
                lines.Add("[]");
                break;
            case JsonArray array:
                WriteArray(lines, "", "", array, 0, tabular: true);
                break;
            default:
                string text = Primitive(value);
                lines.Add(text.StartsWith('\uFEFF') ? Quote(text) : text);
                break;
        }

        return string.Join('\n', lines);
    }

    private static void WriteFields(List<string> lines, JsonObject map, int depth)
    {
        foreach ((string key, JsonNode? value) in map)
        {
            WriteField(lines, Pad(depth), Key(key), value, depth);
        }
    }

    /// <summary>
    /// Writes one field. <paramref name="lead"/> is what stands before the key: the indentation, or the hyphen of
    /// the list item whose first field this is; either way the field's own content sits below <paramref name="depth"/>.
    /// </summary>
    private static void WriteField(List<string> lines, string lead, string key, JsonNode? value, int depth)
    {
        switch (value)
        {
            case JsonObject map when Columns(map) is { } columns:
                WriteKeyedTable(lines, lead + key, map, columns, depth);
                break;
            case JsonObject map:
                lines.Add(lead + key + ":");
                WriteFields(lines, map, depth + 1);
                break;
            case JsonArray { Count: 0 }:
                lines.Add(lead + key + ": []");
                break;
            case JsonArray array:
                WriteArray(lines, lead, key, array, depth, tabular: true);
                break;
            default:
                lines.Add(lead + key + ": " + Primitive(value));
                break;
        }
    }

    private static void WriteArray(List<string> lines, string lead, string key, JsonArray array, int depth, bool tabular)
    {
        string header = string.Create(CultureInfo.InvariantCulture, $"{lead}{key}[{array.Count}]");
        if (array.All(IsPrimitive))
        {
            // Only an empty array inside a list gets here without elements; it has no value after the colon.
            lines.Add(array.Count == 0 ? header + ":" : header + ": " + string.Join(',', array.Select(Primitive)));
            return;
        }

        if (tabular && Columns([.. array]) is { } columns)
        {
            lines.Add(header + FieldList(columns) + ":");
            foreach (JsonNode? row in array)
            {
                lines.Add(Pad(depth + 1) + Row((JsonObject)row!, columns));
            }

            return;
        }

        lines.Add(header + ":");
        foreach (JsonNode? item in array)
        {
            WriteItem(lines, item, depth + 1);
        }
    }

    private static void WriteItem(List<string> lines, JsonNode? item, int depth)
    {
        string hyphen = Pad(depth) + "- ";
        switch (item)
        {
            case JsonObject { Count: 0 }:
                lines.Add(Pad(depth) + "-");
                break;
            case JsonObject map:
                bool first = true;
                foreach ((string key, JsonNode? value) in map)
                {
                    WriteField(lines, first ? hyphen : Pad(depth + 1), Key(key), value, depth + 1);
                    first = false;
                }

                break;
            case JsonArray array:
                // A table needs a key or the document root, so an array directly in a list is always a list.
                WriteArray(lines, hyphen, "", array, depth, tabular: false);
                break;
            default:
                lines.Add(hyphen + Primitive(item));
                break;
        }
    }

    private static void WriteKeyedTable(List<string> lines, string start, JsonObject map, List<Column> columns, int depth)
    {
        lines.Add(string.Create(CultureInfo.InvariantCulture, $"{start}[{map.Count}:]{FieldList(columns)}:"));
        foreach ((string key, JsonNode? value) in map)
        {
            lines.Add(Pad(depth + 1) + Key(key) + ": " + Row((JsonObject)value!, columns));
        }
    }

    /// <summary>A table's column: a field with primitive values, or a group of columns when its values are objects.</summary>
    private sealed record Column(string Name, List<Column>? Group);

    /// <summary>The columns when an object's values form a table (two or more uniform objects); otherwise null.</summary>
    private static List<Column>? Columns(JsonObject map) =>
        map.Count < 2 ? null : Columns([.. map.Select(field => field.Value)]);

    /// <summary>The columns when every value is an object with the same keys and table-shaped fields; otherwise null.</summary>
    private static List<Column>? Columns(List<JsonNode?> values)
    {
        if (values[0] is not JsonObject { Count: > 0 } head
            || !values.TrueForAll(v => v is JsonObject o && o.Count == head.Count && head.All(field => o.ContainsKey(field.Key))))
        {
            return null;
        }

        var columns = new List<Column>(head.Count);
        foreach ((string key, JsonNode? _) in head)
        {
            List<JsonNode?> cells = [.. values.Select(v => v![key])];
            if (cells.TrueForAll(IsPrimitive))
            {
                columns.Add(new Column(key, null));
            }
            else if (Columns(cells) is { } group)
            {
                columns.Add(new Column(key, group));
            }
            else
            {
                return null;
            }
        }

        return columns;
    }

    private static string FieldList(List<Column> columns) =>
        "{" + string.Join(',', columns.Select(c => Key(c.Name) + (c.Group is null ? "" : FieldList(c.Group)))) + "}";

    private static string Row(JsonObject row, List<Column> columns) =>
        string.Join(',', columns.Select(c => c.Group is null ? Primitive(row[c.Name]) : Row((JsonObject)row[c.Name]!, c.Group)));

    private static bool IsPrimitive(JsonNode? node) => node is null or JsonValue;

    private static string Pad(int depth) => string.Concat(Enumerable.Repeat(Indent, depth));

    private static string Primitive(JsonNode? node) => node is null
        ? "null"
        : node.GetValueKind() switch
        {
            JsonValueKind.String => Text(node.GetValue<string>()),
            JsonValueKind.Number => Number(node.ToJsonString()),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => "null",
        };

    private static string Key(string key) =>
        key.Length > 0 && (char.IsAsciiLetter(key[0]) || key[0] == '_') && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.')
            ? key
            : Quote(key);

    private static string Text(string value) => NeedsQuotes(value) ? Quote(value) : CheckSurrogates(value);

    private static bool NeedsQuotes(string value) =>
        value.Length == 0
        || value is "true" or "false" or "null"
        || value[0] is ' ' or '-' or '#'
        || value[^1] == ' '
        || value.Any(c => c < ' ' || c is ':' or '"' or '\\' or '[' or ']' or '{' or '}' or ',')
        || LooksNumeric(value);

    /// <summary>Digits with an optional sign, fraction and exponent, leading zeros included: a reader could take it for a number.</summary>
    private static bool LooksNumeric(string value)
    {
        int i = value[0] is '+' or '-' ? 1 : 0;
        if (!Digits(value, ref i))
        {
            return false;
        }

        if (i < value.Length && value[i] == '.')
        {
            i++;
            if (!Digits(value, ref i))
            {
                return false;
            }
        }

        if (i < value.Length && value[i] is 'e' or 'E')
        {
            i++;
            if (i < value.Length && value[i] is '+' or '-')
            {
                i++;
            }

            if (!Digits(value, ref i))
            {
                return false;
            }
        }

        return i == value.Length;
    }

    private static bool Digits(string value, ref int index)
    {
        int start = index;
        while (index < value.Length && char.IsAsciiDigit(value[index]))
        {
            index++;
        }

        return index > start;
    }

    private static string Quote(string value)
    {
        CheckSurrogates(value);
        var text = new StringBuilder(value.Length + 2).Append('"');
        foreach (char c in value)
        {
            _ = c switch
            {
                '\\' => text.Append("\\\\"),
                '"' => text.Append("\\\""),
                '\n' => text.Append("\\n"),
                '\r' => text.Append("\\r"),
                '\t' => text.Append("\\t"),
                < ' ' => text.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:x4}"),
                _ => text.Append(c),
            };
        }

        return text.Append('"').ToString();
    }

    private static string CheckSurrogates(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            if (!char.IsSurrogate(value[i]))
            {
                continue;
            }

            if (i + 1 < value.Length && char.IsSurrogatePair(value[i], value[i + 1]))
            {
                i++;
                continue;
            }

            throw new ArgumentException("TOON cannot represent a string with an unpaired surrogate.", nameof(value));
        }

        return value;
    }

    /// <summary>
    /// A JSON number in TOON's canonical form: no exponent from 1e-6 up to 1e21, no trailing zeros, no negative
    /// zero. Works on the digits, so no precision is lost.
    /// </summary>
    private static string Number(string json)
    {
        bool negative = json[0] == '-';
        string body = negative ? json[1..] : json;
        int exponent = 0;
        int e = body.IndexOfAny(['e', 'E']);
        if (e >= 0)
        {
            exponent = int.Parse(body.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            body = body[..e];
        }

        int dot = body.IndexOf('.', StringComparison.Ordinal);
        string digits = dot < 0 ? body : body.Remove(dot, 1);

        // The value is 0.<digits> times ten to the power of point.
        int point = (dot < 0 ? body.Length : dot) + exponent;
        int zeros = digits.Length - digits.TrimStart('0').Length;
        point -= zeros;
        digits = digits.Trim('0');
        if (digits.Length == 0)
        {
            return "0";
        }

        string sign = negative ? "-" : "";
        if (point is < -5 or > 21)
        {
            string fraction = digits.Length > 1 ? "." + digits[1..] : "";
            return string.Create(CultureInfo.InvariantCulture, $"{sign}{digits[0]}{fraction}e{(point > 0 ? "+" : "-")}{Math.Abs(point - 1)}");
        }

        return point <= 0 ? $"{sign}0.{new string('0', -point)}{digits}"
            : point >= digits.Length ? sign + digits.PadRight(point, '0')
            : $"{sign}{digits[..point]}.{digits[point..]}";
    }
}

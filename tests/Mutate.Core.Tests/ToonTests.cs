using System.Text.Json.Nodes;

namespace MutateNet.Core.Tests;

public sealed class ToonTests
{
    /// <summary>The specification's own encoder tests, those that use the default options.</summary>
    public static TheoryData<string, string> SpecificationTests() =>
        Tests("ToonFixtures/", options => options is not JsonObject { Count: > 0 });

    /// <summary>The specification's own decoder tests, those for the strict mode and two spaces per level.</summary>
    public static TheoryData<string, string> DecoderTests() =>
        Tests("ToonDecodeFixtures/", options => (bool?)options?["strict"] != false && (int?)options?["indentSize"] is null or 2);

    private static TheoryData<string, string> Tests(string folder, Func<JsonNode?, bool> selected)
    {
        var data = new TheoryData<string, string>();
        foreach (string resource in typeof(ToonTests).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(folder, StringComparison.Ordinal)))
        {
            foreach (JsonNode? test in Fixture(resource))
            {
                if (selected(test!["options"]))
                {
                    data.Add(resource, test["name"]!.GetValue<string>());
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SpecificationTests))]
    public void Encodes_as_the_specification_says(string resource, string name)
    {
        JsonNode test = Fixture(resource).Single(t => t!["name"]!.GetValue<string>() == name)!;

        Assert.Equal(test["expected"]!.GetValue<string>(), Toon.Encode(test["input"]));
    }

    [Fact]
    public void The_specification_tests_are_found()
    {
        Assert.True(SpecificationTests().Count > 100);
        Assert.True(DecoderTests().Count > 200, $"{DecoderTests().Count}");
    }

    [Theory]
    [MemberData(nameof(DecoderTests))]
    public void Decodes_as_the_specification_says(string resource, string name)
    {
        JsonNode test = Fixture(resource).Single(t => t!["name"]!.GetValue<string>() == name)!;
        string input = test["input"]!.GetValue<string>();

        if ((bool?)test["shouldError"] == true)
        {
            Assert.StartsWith("line ", Assert.Throws<FormatException>(() => Toon.Decode(input)).Message, StringComparison.Ordinal);
            return;
        }

        JsonNode? value = Toon.Decode(input);
        Assert.True(JsonNode.DeepEquals(test["expected"], value), $"expected {test["expected"]?.ToJsonString()}, got {value?.ToJsonString()}");
    }

    [Theory]
    [MemberData(nameof(SpecificationTests))]
    public void What_it_encodes_it_decodes(string resource, string name)
    {
        JsonNode test = Fixture(resource).Single(t => t!["name"]!.GetValue<string>() == name)!;

        // Tables may change the order of an object's keys, which DeepEquals does not look at.
        Assert.True(JsonNode.DeepEquals(test["input"], Toon.Decode(test["expected"]!.GetValue<string>())));
    }

    [Theory]
    [InlineData("a: 1\n\n# note\nreporters[2]: json", "line 4: [2] announces 2 item(s), but there are 1.")]
    [InlineData("a: 1\na: 2", "line 2: 'a' is there twice.")]
    [InlineData("a: 1\n   b: 2", "line 2: indent with a multiple of 2 spaces.")]
    [InlineData("a: 1\nb", "line 2: expected 'key: value', got 'b'.")]
    [InlineData("a: \"C:\\dev\"", "line 1: \\d is not a valid escape in \"C:\\dev\" (write \\\\ for a backslash).")]
    [InlineData("a[2]:\n  - 1\n\n  - 2", "line 3: no empty lines between the items of a list or table.")]
    [InlineData("a[1]{b,c}:\n  1", "line 2: the table has 2 column(s), but this row has 1 value(s).")]
    [InlineData("a:\n\tb: 1", "line 2: indent with spaces, not tabs.")]
    [InlineData("  a: 1", "line 1: the first line must not be indented.")]
    [InlineData("[2]: 1,2\nb: 3", "line 2: there is content after the end of the document's value.")]
    [InlineData("a: 1\n  b: 2", "line 2: this line is indented too far.")]
    [InlineData("a: 1\n[2]: 1,2", "line 2: an array needs a key here.")]
    [InlineData("a[1]:\n  - [1]{b}:\n    1", "line 2: a table needs a key here.")]
    [InlineData("a [1]: x", "line 1: no space between a key and its [.")]
    [InlineData("a[x]: 1", "line 1: expected a number of items such as [3], got '[x]: 1'.")]
    [InlineData("a[1]x: 1", "line 1: expected ':' after 'a[1]'.")]
    [InlineData("a[1]{b}: 1", "line 1: the rows of a table start on the next line.")]
    [InlineData("a[1]{b {c}}:\n  1", "line 1: no space between a column name and its {.")]
    [InlineData("a[1]{b,}:\n  1", "line 1: a column name is missing.")]
    [InlineData("a[1]{b,b}:\n  1,2", "line 1: the column 'b' is there twice.")]
    [InlineData("a[1]{b|c}:\n  1,2", "line 1: the list of column names is not valid.")]
    [InlineData("a: \"b\" c", "line 1: there is text after the closing quote in \"b\" c.")]
    [InlineData("a: \"b", "line 1: the closing quote is missing in \"b.")]
    [InlineData("a: \"\\u004", "line 1: \\u is not a valid escape in \"\\u004 (write \\\\ for a backslash).")]
    [InlineData("a: \"\\", "line 1: \\\0 is not a valid escape in \"\\ (write \\\\ for a backslash).")]
    [InlineData("a[1:]", "line 1: a table with keys needs its column names in { }.")]
    [InlineData("a[1:]{b}:\n  c 1", "line 2: expected 'key: values', got 'c 1'.")]
    [InlineData("a[2]{b:", "line 1: the list of column names is not valid.")]
    [InlineData("a[2]{b{c:}", "line 1: the list of column names is not valid.")]
    [InlineData("a[2]{b{c:} ", "line 1: the list of column names is not valid.")]
    [InlineData("a[2]{b:}", "line 1: expected ':' after 'a[2]{b:}'.")]
    [InlineData("a: \"\\u0041", "line 1: the closing quote is missing in \"\\u0041.")]
    public void An_error_says_where_and_what(string toon, string message) =>
        Should.Throw<FormatException>(() => Toon.Decode(toon)).Message.ShouldBe(message);

    [Theory]
    [InlineData("1e-6", "0.000001")]
    [InlineData("1.50E+3", "1500")]
    [InlineData("-0.0", "0")]
    [InlineData("46.67", "46.67")]
    [InlineData("0.05", "0.05")]
    [InlineData("1e-7", "1e-7")]
    [InlineData("1.25e21", "1.25e+21")]
    [InlineData("100000000000000000000", "100000000000000000000")]
    public void Numbers_are_canonical(string json, string expected) => Assert.Equal(expected, Toon.Encode(JsonNode.Parse(json)));

    [Fact]
    public void An_unpaired_surrogate_is_refused() => Assert.Throws<ArgumentException>(() => Toon.Encode(JsonValue.Create("a\ud800b")));

    private static JsonArray Fixture(string resource)
    {
        using Stream stream = typeof(ToonTests).Assembly.GetManifestResourceStream(resource)!;
        return JsonNode.Parse(stream)!["tests"]!.AsArray();
    }

    [Theory]
    [InlineData("a[2]: ,b", """{"a":["","b"]}""")]
    [InlineData("a[1]{b,c}:\n  ,x:y", """{"a":[{"b":"","c":"x:y"}]}""")]
    [InlineData("a:\nb: 1", """{"a":{},"b":1}""")]
    [InlineData(":x", """{"":"x"}""")]
    [InlineData("a: b[1]: 2", """{"a":"b[1]: 2"}""")]
    [InlineData("a[1]{b}:\n  1\n:c", """{"a":[{"b":1}],"":"c"}""")]
    public void Edges_of_a_line_are_read(string toon, string json) => Toon.Decode(toon)!.ToJsonString().ShouldBe(json);

    [Fact]
    public void A_text_is_needed() => Should.Throw<ArgumentNullException>(() => Toon.Decode(null!)).ParamName.ShouldBe("text");
}

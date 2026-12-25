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
    public void An_error_says_where_and_what(string toon, string message) =>
        Assert.Equal(message, Assert.Throws<FormatException>(() => Toon.Decode(toon)).Message);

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
}

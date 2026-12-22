using System.Text.Json.Nodes;

namespace MutateNet.Core.Tests;

public sealed class ToonTests
{
    /// <summary>The specification's own encoder tests, those that use the default options.</summary>
    public static TheoryData<string, string> SpecificationTests()
    {
        var data = new TheoryData<string, string>();
        foreach (string resource in typeof(ToonTests).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("ToonFixtures/", StringComparison.Ordinal)))
        {
            foreach (JsonNode? test in Fixture(resource))
            {
                if (test!["options"] is not JsonObject { Count: > 0 })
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
    public void The_specification_tests_are_found() => Assert.True(SpecificationTests().Count > 100);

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

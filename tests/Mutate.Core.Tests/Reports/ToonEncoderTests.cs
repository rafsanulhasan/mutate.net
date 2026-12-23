using System.Text.Json.Nodes;

namespace MutateNet.Core.Tests;

public sealed class ToonEncoderTests
{
    [Theory]
    [InlineData("1.", "1.")]
    [InlineData("1.x", "1.x")]
    [InlineData("1e", "1e")]
    [InlineData("1e+", "1e+")]
    [InlineData("1e+x", "1e+x")]
    [InlineData("1.5e-3", "\"1.5e-3\"")]
    [InlineData("007", "\"007\"")]
    [InlineData("a😀b", "a😀b")]
    [InlineData("a:😀", "\"a:😀\"")]
    public void Text_is_quoted_only_when_it_could_be_read_as_something_else(string text, string expected) =>
        Assert.Equal(expected, Toon.Encode(JsonValue.Create(text)));

    [Fact]
    public void Any_unpaired_surrogate_is_refused_with_the_reason()
    {
        // The second one would be quoted. (An attribute cannot hold these, so they are not inline data.)
        foreach (string text in (string[])["a\ud800", "a:\ud800", "\udc00\ud800", "😀\ud800"])
        {
            ArgumentException error = Assert.Throws<ArgumentException>("value", () => Toon.Encode(JsonValue.Create(text)));

            Assert.StartsWith("TOON cannot represent a string with an unpaired surrogate.", error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Objects_whose_keys_differ_in_part_are_a_list() =>
        Assert.Equal(
            "[2]:\n  - a: 1\n    b: 2\n  - a: 1\n    c: 2",
            Toon.Encode(JsonNode.Parse("""[{ "a": 1, "b": 2 }, { "a": 1, "c": 2 }]""")));

    [Theory]
    [InlineData("0.5", "0.5")]
    [InlineData("-12.30", "-12.3")]
    [InlineData("1.25e-9", "1.25e-9")]
    [InlineData("-2E+30", "-2e+30")]
    [InlineData("0.000001", "0.000001")]
    [InlineData("0.0000001", "1e-7")]
    [InlineData("1e21", "1e+21")]
    [InlineData("1e20", "100000000000000000000")]
    [InlineData("12e1", "120")]
    [InlineData("1234e-2", "12.34")]
    [InlineData("0e5", "0")]
    [InlineData("true", "true")]
    [InlineData("false", "false")]
    [InlineData("null", "null")]
    [InlineData("[]", "[]")]
    [InlineData("{}", "")]
    public void Values_are_canonical(string json, string expected) => Assert.Equal(expected, Toon.Encode(JsonNode.Parse(json)));
}

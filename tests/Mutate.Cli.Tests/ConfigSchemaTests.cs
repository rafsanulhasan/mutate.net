using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using MutateNet.Core;
using MutateNet.JavaScript;

namespace MutateNet.Cli.Tests;

/// <summary>schema/mutate.schema.json, which <c>init</c> and <c>migrate</c> name in the config files they write, against the config the tool reads.</summary>
public sealed class ConfigSchemaTests
{
    private const string Address = "https://raw.githubusercontent.com/rafsanulhasan/mutate.net/main/";

    private static readonly JsonObject s_schema = Load();

    private static JsonObject Load(string address = MutateConfig.SchemaAddress, [CallerFilePath] string thisFile = "")
    {
        string id = new Uri(address).AbsoluteUri;
        Assert.StartsWith(Address, id, StringComparison.Ordinal);
        string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));
        return JsonNode.Parse(File.ReadAllText(Path.Combine(root, id[Address.Length..])))!.AsObject();
    }

    /// <summary>Each property's path and JSON type, nested objects included; null, which the tool reads as unset, is left out.</summary>
    private static IEnumerable<string> Shape(JsonNode schema, string prefix = "")
    {
        foreach ((string name, JsonNode? property) in schema["properties"]!.AsObject())
        {
            string path = prefix + name;
            if (property is JsonValue)
            {
                // The schema "true": any value.
                yield return $"{path}: any";
                continue;
            }

            string[] types = property!["type"]! switch
            {
                JsonArray several => [.. several.Select(t => (string)t!).Where(t => t != "null")],
                JsonNode one => [(string)one!],
            };
            string items = property["items"] is { } item ? $" of {TypeOf(item)}" : property["additionalProperties"] is JsonObject value ? $" of {TypeOf(value)}" : "";
            yield return $"{path}: {string.Join("|", types.Order(StringComparer.Ordinal))}{items}";
            if (property["properties"] is not null)
            {
                foreach (string nested in Shape(property, path + "."))
                {
                    yield return nested;
                }
            }
        }
    }

    private static string TypeOf(JsonNode schema) => schema["type"] is JsonArray several ? (string)several.First(t => (string)t! != "null")! : (string)schema["type"]!;

    private static string[] Values(string property) => [.. s_schema["properties"]![property]!["enum"]!.AsArray().Select(v => (string)v!)];

    [Fact]
    public void The_schema_has_every_setting_of_the_config_with_its_type_and_no_other()
    {
        JsonNode config = CliJsonContext.Default.MutateConfig.GetJsonSchemaAsNode();
        var shared = (JsonObject)s_schema.DeepClone();
        Assert.True(shared["properties"]!.AsObject().Remove("languages"));

        // The property seed is read as any JSON value: a whole number or "random".
        Assert.Equal(
            Shape(config).Select(p => p == "propertySeed: any" ? "propertySeed: integer|string" : p).Order(StringComparer.Ordinal),
            Shape(shared).Order(StringComparer.Ordinal));
        Assert.Equal(MutateConfig.SchemaAddress, (string?)s_schema["$id"]);
    }

    public static TheoryData<string, string> Languages => [.. ConfigFiles.Languages.Select(l => (l.Name, l.Component))];

    [Theory]
    [MemberData(nameof(Languages))]
    public void Each_language_has_its_own_settings_and_a_schema_for_its_file(string name, string component)
    {
        JsonNode section = s_schema["definitions"]![name]!;
        Assert.Equal($"#/definitions/{name}", (string?)s_schema["properties"]!["languages"]!["properties"]![name]!["$ref"]);
        Assert.False((bool)section["additionalProperties"]!);
        Assert.Equal(
            ConfigFiles.SettingNames.Where(s => !ConfigFiles.LanguageSettings.TryGetValue(s, out string[]? only) || only.Contains(component)).Order(StringComparer.Ordinal),
            section["properties"]!.AsObject().Select(p => p.Key).Order(StringComparer.Ordinal));
        Assert.All(section["properties"]!.AsObject(), p => Assert.Equal($"#/properties/{p.Key}", (string?)p.Value!["$ref"]));

        JsonObject own = Load(MutateConfig.SchemaAddressOf(name));
        Assert.Equal(MutateConfig.SchemaAddressOf(name), (string?)own["$id"]);
        Assert.Equal($"mutate.schema.json#/definitions/{name}", (string?)Assert.Single(own["allOf"]!.AsArray())!["$ref"]);
    }

    [Fact]
    public void Every_setting_is_described_and_an_unknown_one_is_an_error()
    {
        JsonObject[] objects = [s_schema, s_schema["properties"]!["thresholds"]!.AsObject(), s_schema["properties"]!["dashboard"]!.AsObject()];

        Assert.All(objects, o =>
        {
            Assert.False((bool)o["additionalProperties"]!);
            Assert.All(o["properties"]!.AsObject(), p => Assert.False(string.IsNullOrWhiteSpace((string?)p.Value!["description"]), p.Key));
        });
    }

    [Fact]
    public void The_values_it_offers_are_the_ones_the_tool_knows()
    {
        Assert.Equal(MutatorProfiles.Names, Values("mutatorProfile"));
        Assert.Equal(MutationLevels.Names, Values("mutationLevel"));
        Assert.Equal(JavaScriptTestRunnerOptions.Runners, Values("testRunner"));
    }

    [Fact]
    public async Task What_init_writes_fits_the_schema()
    {
        using var box = new CliSandbox();
        box.Write("Shop.csproj");

        Assert.Equal(0, (await box.RunAsync("init")).Item1);

        JsonObject written = JsonNode.Parse(box.Read("mutate.json"))!.AsObject();
        Assert.Equal(MutateConfig.SchemaAddress, (string?)written["$schema"]);
        Assert.All(written, p => Assert.True(s_schema["properties"]!.AsObject().ContainsKey(p.Key), p.Key));
    }
}

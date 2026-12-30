using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.RegularExpressions;
using MutateNet.Core;
using MutateNet.JavaScript;

namespace MutateNet.Cli.Tests;

/// <summary>schema/mutate.schema.json, which <c>init</c> and <c>migrate</c> name in the config files they write, against the config the tool reads.</summary>
public sealed partial class ConfigSchemaTests
{
    private const string Address = "https://raw.githubusercontent.com/rafsanulhasan/mutate.net/main/";

    private static readonly JsonObject s_schema = Load();

    private static JsonObject Load(string address = MutateConfig.SchemaAddress)
    {
        string id = new Uri(address).AbsoluteUri;
        Assert.StartsWith(Address, id, StringComparison.Ordinal);
        return JsonNode.Parse(ReadDocument(id[Address.Length..]))!.AsObject();
    }

    private static string ReadDocument(string path) => File.ReadAllText(Path.Combine(Root(), path));

    private static string Root([CallerFilePath] string thisFile = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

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

    [Fact]
    public async Task What_migrate_writes_fits_the_schema()
    {
        using var box = new CliSandbox();
        box.Write("src/Bank.Application/Bank.Application.csproj");
        box.Write("tests/Bank.Application.Tests/Bank.Application.Tests.csproj");
        // Every setting of a Stryker.NET config that mutate.net has too.
        box.Write("stryker-config.json", """
            {
              "stryker-config": {
                "project": "Bank.Application.csproj",
                "test-projects": ["tests/Bank.Application.Tests/Bank.Application.Tests.csproj"],
                "mutate": ["**/*.cs", "!Statements/**"],
                "ignore-mutations": ["string", "linq.FirstOrDefault"],
                "ignore-methods": ["*Log*", "Console.Write*"],
                "mutation-level": "Advanced",
                "reporters": ["html", "json", "markdown"],
                "thresholds": { "high": 90, "low": 70, "break": 50 },
                "concurrency": 4,
                "additional-timeout": 3000,
                "configuration": "Debug",
                "target-framework": "net11.0",
                "since": { "target": "main" },
                "baseline": { "enabled": true },
                "test-case-filter": "Category!=Slow"
              }
            }
            """);

        (int exit, string output, string error) = await box.RunAsync("migrate");

        exit.ShouldBe(0, output + error);
        JsonObject written = JsonNode.Parse(box.Read("mutate.json"))!.AsObject();
        Assert.Multiple(
            () => written.ShouldContainKey("ignoreMethods"),
            () => written.Count.ShouldBeGreaterThan(12),
            () => Misfits(written, s_schema).ShouldBeEmpty());
    }

    /// <summary>What of a config is not in the schema, or of another type or value than the schema has.</summary>
    private static IEnumerable<string> Misfits(JsonObject config, JsonNode schema, string prefix = "")
    {
        foreach ((string name, JsonNode? value) in config)
        {
            JsonNode? property = schema["properties"]![name];
            if (property is null)
            {
                if (schema["additionalProperties"] is not JsonObject)
                {
                    yield return prefix + name;
                }

                continue;
            }

            string kind = value?.GetValueKind() switch
            {
                null => "null",
                JsonValueKind.True or JsonValueKind.False => "boolean",
                JsonValueKind.Number => "number",
                var other => other.ToString()!.ToLowerInvariant(),
            };
            string[] types = property["type"] is JsonArray several ? [.. several.Select(t => (string)t!)] : [(string)property["type"]!];
            if (!types.Contains(kind) && !(kind == "number" && types.Contains("integer")))
            {
                yield return $"{prefix}{name}: {kind}";
            }
            else if (kind == "string" && property["enum"] is JsonArray values && !values.Any(v => (string?)v == (string)value!))
            {
                yield return $"{prefix}{name}: {value}";
            }
            else if (value is JsonObject nested && property["properties"] is not null)
            {
                foreach (string misfit in Misfits(nested, property, prefix + name + "."))
                {
                    yield return misfit;
                }
            }
        }
    }

    [Fact]
    public async Task Every_setting_and_every_option_is_in_the_help_and_in_the_docs()
    {
        using var box = new CliSandbox();
        string help = (await box.RunAsync("--help")).Item2;
        string docs = ReadDocument("docs/configuration.md");
        Dictionary<string, string> documented = Setting().Matches(docs).ToDictionary(m => m.Groups["name"].Value, m => m.Groups["option"].Value, StringComparer.Ordinal);
        string[] settings =
        [
            .. s_schema["properties"]!.AsObject().Where(p => p.Key is not ("$schema" or "languages"))
                .SelectMany(p => p.Value!["properties"] is JsonObject nested ? nested.Select(n => $"{p.Key}.{n.Key}") : [p.Key]),
        ];

        Assert.Multiple(
            () => documented.Keys.ShouldBe(settings, ignoreOrder: true),
            () => documented.Values.Where(o => !CommandLine.Names.Contains(o)).ShouldBeEmpty(),
            () => CommandLine.Names.Where(o => !IsIn(help, o)).ShouldBeEmpty());

        // Every option of a run is in a document too.
        string all = string.Concat(Directory.GetFiles(Path.Combine(Root(), "docs"), "*.md").Append(Path.Combine(Root(), "README.md")).Select(File.ReadAllText));
        CommandLine.Names.Where(o => o.StartsWith("--", StringComparison.Ordinal) && !IsIn(all, o)).ShouldBeEmpty();
    }

    private static bool IsIn(string text, string option) => Regex.IsMatch(text, $@"(?<![\w-]){Regex.Escape(option)}(?![\w-])");

    [GeneratedRegex(@"^\| `(?<name>[\w.]+)` \| `(?<option>--[\w-]+)`", RegexOptions.Multiline)]
    private static partial Regex Setting();
}

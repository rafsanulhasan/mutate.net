using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MutateNet.Dashboard;

/// <summary>The service's <c>settings.json</c>: the same settings as <c>appsettings.json</c>, kept across upgrades.</summary>
internal static class ServiceSettings
{
    private static readonly JsonSerializerOptions s_indented = new() { WriteIndented = true };
    private static readonly JsonDocumentOptions s_lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>
    /// Creates the file with a new upload key, or changes only the address of an existing one.
    /// Returns the new key; the file holds its hash.
    /// </summary>
    public static string? Write(ServicePaths paths, string? urls)
    {
        Directory.CreateDirectory(paths.SettingsDirectory);
        Directory.CreateDirectory(paths.DataDirectory);
        if (File.Exists(paths.SettingsFile))
        {
            if (urls is not null)
            {
                JsonObject existing = Read(paths);
                existing["Urls"] = urls;
                Save(paths, existing);
            }

            return null;
        }

        string key = RandomNumberGenerator.GetHexString(48, lowercase: true);
        Save(paths, new JsonObject
        {
            ["Urls"] = urls ?? ServiceCommand.DefaultUrls,
            ["Dashboard"] = new JsonObject
            {
                ["Database"] = paths.Database,
                ["ApiKeys"] = new JsonArray(ApiKeyValidator.HashForConfig(key)),
            },
        });
        return key;
    }

    public static string? ReadUrls(ServicePaths paths) => Read(paths)["Urls"]?.ToString();

    private static JsonObject Read(ServicePaths paths) =>
        JsonNode.Parse(File.ReadAllText(paths.SettingsFile), documentOptions: s_lenient) as JsonObject
            ?? throw new JsonException($"{paths.SettingsFile} is not a JSON object.");

    private static void Save(ServicePaths paths, JsonObject settings) =>
        File.WriteAllText(paths.SettingsFile, settings.ToJsonString(s_indented) + Environment.NewLine);
}

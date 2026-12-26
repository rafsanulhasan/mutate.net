using System.Text.Json;
using System.Text.Json.Nodes;
using Mono.Cecil;

namespace MutateNet.Mtp;

/// <summary>
/// Limits how many tests an xUnit v3 host runs side by side, in the settings file of the sandbox. xUnit runs as many as
/// the machine has cores, in every host; with a host for each core, and tests that keep them busy, tests that do not matter for
/// a mutant then slow down the one that kills it.
/// </summary>
internal static class XunitThreads
{
    /// <summary>From this share of busy cores on (as the coverage pass measured it) the hosts get fewer threads.</summary>
    public const double BusyThreshold = 0.6;

    private const string FileName = "xunit.runner.json";
    private const string Setting = "maxParallelThreads";

    /// <summary>The threads for each of <paramref name="hosts"/> hosts, so that together they have at least one for each core.</summary>
    public static int For(int cores, int hosts) => (cores + hosts - 1) / hosts;

    /// <summary>
    /// Writes the limit for <paramref name="testApplication"/>, a copy in the sandbox. False when the project sets a limit of its own
    /// (in its settings file or in an attribute) or its settings cannot be read: those stay as they are.
    /// </summary>
    public static bool Limit(string testApplication, int threads)
    {
        string directory = Path.GetDirectoryName(testApplication)!;
        // xUnit reads the first of the two that is there.
        string own = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(testApplication)}.{FileName}");
        string path = File.Exists(own) ? own : Path.Combine(directory, FileName);
        try
        {
            JsonObject? settings = File.Exists(path)
                ? JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                : [];
            if (settings is null || settings.Any(s => s.Key.Equals(Setting, StringComparison.OrdinalIgnoreCase)) || HasAttribute(testApplication))
            {
                return false;
            }

            settings[Setting] = threads;
            File.WriteAllText(path, settings.ToJsonString());
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return false;
        }
    }

    // [assembly: CollectionBehavior(MaxParallelThreads = 2)]: the settings file would win over it.
    private static bool HasAttribute(string testApplication)
    {
        using ModuleDefinition module = ModuleDefinition.ReadModule(testApplication);
        return module.Assembly.CustomAttributes
            .Where(a => a.AttributeType.Name == "CollectionBehaviorAttribute")
            .SelectMany(a => a.Properties)
            .Any(p => p.Name == "MaxParallelThreads");
    }
}

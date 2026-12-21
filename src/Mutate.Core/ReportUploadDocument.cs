using System.Buffers;
using System.Text.Json;

namespace MutateNet.Core;

/// <summary>
/// The report as uploaded to a mutate.net dashboard: the plain <see cref="MutationReport"/> JSON with one extra,
/// optional top-level property, <c>sources</c>, that maps each project's path to its mutated files' text
/// (<c>{ "sources": { "&lt;project path&gt;": { "&lt;file path&gt;": "&lt;text&gt;" } } }</c>). Readers that do not
/// know the property ignore it, so the document is still a valid mutate-report.json.
/// </summary>
public static class ReportUploadDocument
{
    /// <summary>The name of the extra property.</summary>
    public const string SourcesProperty = "sources";

    /// <summary>Writes the report and the sources as one JSON document.</summary>
    public static void Write(IBufferWriter<byte> output, MutationReport report, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? sources)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(report);
        JsonElement element = JsonSerializer.SerializeToElement(report, ReportJsonContext.Default.MutationReport);
        using var writer = new Utf8JsonWriter(output);
        writer.WriteStartObject();
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!property.NameEquals(SourcesProperty))
            {
                property.WriteTo(writer);
            }
        }

        if (sources is { Count: > 0 })
        {
            writer.WriteStartObject(SourcesProperty);
            foreach ((string project, IReadOnlyDictionary<string, string> files) in sources)
            {
                writer.WriteStartObject(project);
                foreach ((string file, string text) in files)
                {
                    writer.WriteString(file, text);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    /// <summary>Writes the report and the sources as one JSON document and returns its UTF-8 bytes.</summary>
    public static byte[] ToUtf8Bytes(MutationReport report, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? sources)
    {
        var buffer = new ArrayBufferWriter<byte>();
        Write(buffer, report, sources);
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Reads a report and its sources (empty when the document has none). Throws <see cref="JsonException"/> when
    /// the document is not a report.
    /// </summary>
    public static (MutationReport Report, Dictionary<string, Dictionary<string, string>> Sources) Read(ReadOnlyMemory<byte> utf8Json)
    {
        using JsonDocument document = JsonDocument.Parse(utf8Json);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("A report must be a JSON object.");
        }

        MutationReport report = root.Deserialize(ReportJsonContext.Default.MutationReport)
            ?? throw new JsonException("A report must be a JSON object.");
        if (report.Projects is null || report.Phases is null)
        {
            throw new JsonException("A report needs 'projects' and 'phases'.");
        }

        var sources = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        if (root.TryGetProperty(SourcesProperty, out JsonElement sourcesElement) && sourcesElement.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty project in sourcesElement.EnumerateObject())
            {
                if (project.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var files = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (JsonProperty file in project.Value.EnumerateObject())
                {
                    if (file.Value.ValueKind == JsonValueKind.String)
                    {
                        files[file.Name] = file.Value.GetString()!;
                    }
                }

                sources[project.Name] = files;
            }
        }

        return (report, sources);
    }
}

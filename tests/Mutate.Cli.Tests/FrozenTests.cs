using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.RegularExpressions;
using MutateNet.Core;
using Shouldly;

namespace MutateNet.Cli.Tests;

/// <summary>
/// What docs/stability.md promises not to change: the command line, the settings, the report format, the score and the names of the mutators,
/// each listed in a file of docs/frozen. A line that goes missing breaks somebody's script, settings or dashboard. To accept a change on
/// purpose, run these tests once with MUTATE_UPDATE_FROZEN=1, review the difference and say in the changelog what changed.
/// </summary>
public sealed partial class FrozenTests : IDisposable
{
    private readonly CliSandbox _box = new();

    public void Dispose() => _box.Dispose();

    [Fact]
    public async Task The_command_line()
    {
        (int exitCode, string help, _) = await _box.RunAsync("--help");
        exitCode.ShouldBe(0);

        ShouldBeFrozen("command-line.txt", [.. CommandLine(help), .. MutateNet.Cli.CommandLine.Names.Select(n => $"option {n}")]);
    }

    [Fact]
    public void The_settings() =>
        ShouldBeFrozen("settings.txt", Shape(JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "schema", "mutate.schema.json")))!));

    [Fact]
    public void The_report_format() =>
        ShouldBeFrozen("report.txt", [$"schemaVersion = {new MutationReport { ToolVersion = "", StartedAt = default, EndedAt = default, Phases = [], Projects = [], Score = default }.SchemaVersion}",
            .. Shape(ReportJsonContext.Default.MutationReport.GetJsonSchemaAsNode()),
            .. Enum.GetNames<MutantStatus>().Select(s => $"status {s}")]);

    [Fact]
    public void The_names_of_the_mutators() =>
        ShouldBeFrozen("mutators.txt", MutatorNames.All.SelectMany(language => language.Value.Select(id => $"{language.Key} {id}")));

    /// <summary>One mutant of each outcome, and two that were killed: what counts, and how.</summary>
    [Fact]
    public void The_score()
    {
        var score = new MutationScore(Killed: 2, Survived: 1, Timeout: 1, HitLimit: 1, NoCoverage: 1, CompileError: 1, RuntimeError: 1, Ignored: 1, Pending: 0, Unconfirmed: 1, MutationScore.StopsCount);

        Assert.Multiple(
            () => MutationScore.From([]).ScoringRule.ShouldBe(2),
            () => score.Detected.ShouldBe(4),
            () => score.Total.ShouldBe(6),
            () => score.NotCounted.ShouldBe(4),
            () => score.Score.ShouldBe(100.0 * 4 / 6),
            () => score.CoveredScore.ShouldBe(80));
    }

    /// <summary>The commands, each with its options, and the exit codes. What an option does may be worded better at any time.</summary>
    internal static IEnumerable<string> CommandLine(string help)
    {
        string section = "";
        foreach (string line in help.ReplaceLineEndings("\n").Split('\n'))
        {
            if (Section().Match(line) is { Success: true } title)
            {
                section = title.Groups[1].Value;
            }
            else if (section == "Commands" && Command().Match(line) is { Success: true } command)
            {
                yield return $"command {command.Groups[1].Value}";
            }
            else if (section == "Exit codes" && ExitCode().Match(line) is { Success: true } code)
            {
                yield return $"exit code {code.Groups[1].Value}";
            }
            else if (Option().Match(line) is { Success: true } option)
            {
                yield return $"{section}: {option.Value.Trim()}";
            }
        }
    }

    /// <summary>Every property of a JSON schema by its path, with its type and the values it allows.</summary>
    private static IEnumerable<string> Shape(JsonNode root)
    {
        return Of(root, "").Distinct(StringComparer.Ordinal);

        IEnumerable<string> Of(JsonNode? node, string path)
        {
            if (node is JsonObject reference && (string?)reference["$ref"] is { } target)
            {
                node = target.TrimStart('#').Split('/', StringSplitOptions.RemoveEmptyEntries)
                    .Aggregate((JsonNode?)root, (at, part) => at is JsonArray list ? list[int.Parse(part, System.Globalization.CultureInfo.InvariantCulture)] : at![part.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal)]);
            }

            if (node is not JsonObject schema)
            {
                return [$"{path}: any"];
            }

            string type = schema["type"] is JsonArray several ? string.Join('|', several.Select(t => (string)t!).Order(StringComparer.Ordinal)) : (string?)schema["type"] ?? "any";
            string values = schema["enum"] is JsonArray all ? $" ({string.Join(", ", all.Select(v => v?.ToString() ?? "null"))})" : "";
            IEnumerable<string> found = path.Length == 0 ? [] : [$"{path}: {type}{values}"];
            foreach ((string name, JsonNode? property) in schema["properties"] as JsonObject ?? [])
            {
                found = found.Concat(Of(property, path.Length == 0 ? name : $"{path}.{name}"));
            }

            found = schema["items"] is { } item ? found.Concat(Of(item, path + "[]")) : found;
            return schema["additionalProperties"] is JsonObject value ? found.Concat(Of(value, path + ".*")) : found;
        }
    }

    private static void ShouldBeFrozen(string file, IEnumerable<string> lines)
    {
        string path = Path.Combine(Root(), "docs", "frozen", file);
        string[] now = [.. lines.Order(StringComparer.Ordinal)];
        now.ShouldNotBeEmpty();
        if (Environment.GetEnvironmentVariable("MUTATE_UPDATE_FROZEN") == "1")
        {
            File.WriteAllText(path, string.Join('\n', now) + "\n");
        }

        string[] frozen = File.ReadAllLines(path);
        Assert.Multiple(
            () => frozen.Except(now, StringComparer.Ordinal).ShouldBeEmpty($"These are gone or changed, and docs/frozen/{file} promises them."),
            () => now.Except(frozen, StringComparer.Ordinal).ShouldBeEmpty($"These are new. Nothing is added before 1.0 without a decision: see docs/stability.md, then run this test with MUTATE_UPDATE_FROZEN=1."));
    }

    private static string Root([CallerFilePath] string thisFile = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    [GeneratedRegex(@"^(?:Options for )?(\S.*):$")]
    private static partial Regex Section();

    [GeneratedRegex(@"^  ([a-z][a-z-]*(?: [a-z][a-z-]*)?)(?=  | [A-Z]| <)")]
    private static partial Regex Command();

    [GeneratedRegex(@"^  (\d)  ")]
    private static partial Regex ExitCode();

    // "  -p, --project <path>", "      --ts-checker"; a value in <> belongs to it.
    [GeneratedRegex(@"^  (?:-\S+,)*\s*(?:-\S+,\s*)*--[a-z-]+(?: <[^>]+>)?(?=\s|$)")]
    private static partial Regex Option();
}

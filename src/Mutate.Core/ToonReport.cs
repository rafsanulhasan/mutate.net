using System.Text.Json.Nodes;

namespace MutateNet.Core;

/// <summary>
/// The report in TOON, for handing to a language model: the score, the counts, and each file's mutants as a table
/// with the column names written once. It carries what a reader needs to act on a run; the stable keys, the phase
/// timings and the full locations stay in the JSON report, and a mutant's <c>id</c> finds it there.
/// </summary>
public static class ToonReport
{
    /// <summary>The file name the reporter writes.</summary>
    public const string FileName = "mutate-report.toon";

    /// <summary>The report as a TOON document. <paramref name="thresholds"/> defaults to the report's own.</summary>
    public static string Create(MutationReport report, MutationThresholds? thresholds = null) =>
        Toon.Encode(ToJson(report, thresholds));

    /// <summary>The data the TOON document holds.</summary>
    internal static JsonObject ToJson(MutationReport report, MutationThresholds? thresholds)
    {
        thresholds = ReportFormats.ThresholdsFor(report, thresholds);
        MutationScore score = report.Score;
        var root = new JsonObject
        {
            ["tool"] = "mutate.net",
            ["version"] = Text(report.ToolVersion),
            ["startedAt"] = report.StartedAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
            ["seconds"] = Math.Round((report.EndedAt - report.StartedAt).TotalSeconds, 1),
            ["scoringRule"] = Math.Max(MutationScore.StopsLeftOut, score.ScoringRule),
            ["score"] = Rounded(score.Score),
            ["coveredScore"] = Rounded(score.CoveredScore),
            ["level"] = thresholds.Classify(score.Score),
            ["passed"] = !thresholds.Breaks(score.Score),
            ["thresholds"] = new JsonObject { ["high"] = thresholds.High, ["low"] = thresholds.Low, ["break"] = thresholds.Break },
            ["mutants"] = Counts(score),
            ["notCounted"] = NotCounted(score),
        };
        if (Coverage(report.Coverage) is { } coverage)
        {
            root["codeCoverage"] = coverage;
        }

        if (report.Incomplete)
        {
            root["incomplete"] = Text(report.IncompleteReason ?? "yes");
        }

        if (report.EquivalentFiltered is { } equivalent)
        {
            root["equivalentFiltered"] = equivalent;
        }

        if (report.FlakyTests is { Count: > 0 } flaky)
        {
            root["flakyTests"] = Strings(flaky);
        }

        if (report.Audit is { } audit)
        {
            var mutants = new JsonArray([.. audit.Mutants.Select(m => new JsonObject
            {
                ["id"] = m.Id,
                ["status"] = m.Status.ToString(),
                ["reused"] = m.Reused,
                ["auditStatus"] = m.AuditStatus.ToString(),
                ["outcome"] = m.Outcome.ToString(),
                ["killingTest"] = Text(m.KillingTest),
            })]);
            root["audit"] = new JsonObject { ["percent"] = audit.Percent, ["summary"] = Text(audit.Summary), ["mutants"] = mutants };
        }

        // Columns that would be empty in every row of the report are left out; the others are the same in each table.
        Mutant[] all = [.. report.Projects.SelectMany(p => p.Files.SelectMany(f => f.Mutants))];
        (string Name, Func<Mutant, JsonNode?> Value)[] optional =
        [
            .. new (string Name, Func<Mutant, JsonNode?> Value, Func<Mutant, bool> Used)[]
            {
                ("coveringTests", m => m.CoveringTests, m => m.CoveringTests is not null),
                ("killedBy", m => Text(m.KillingTest), m => m.KillingTest is not null),
                ("killConfirmed", m => m.KillConfirmed, m => m.KillConfirmed),
                ("reason", m => Text(m.StatusReason), m => m.StatusReason is not null),
                ("severity", m => Text(m.Severity?.ToString()), m => m.Severity is not null),
                ("static", m => m.Static, m => m.Static),
                ("origin", m => Text(m.Origin), m => m.Origin is not null),
                ("reused", m => m.Reused, m => m.Reused),
            }.Where(column => all.Any(column.Used)).Select(column => (column.Name, column.Value)),
        ];

        root["projects"] = new JsonArray([.. report.Projects.Select(p => Project(p, score.ScoringRule, optional))]);
        return root;
    }

    private static JsonObject Project(ReportProject project, int scoringRule, (string Name, Func<Mutant, JsonNode?> Value)[] optional)
    {
        var files = new JsonArray();
        foreach (ReportFile file in project.Files)
        {
            var rows = new JsonArray();
            foreach (Mutant mutant in file.Mutants.OrderBy(m => m.Location.StartLine).ThenBy(m => m.Location.StartColumn).ThenBy(m => m.Id))
            {
                var row = new JsonObject
                {
                    ["id"] = mutant.Id,
                    ["line"] = mutant.Location.StartLine,
                    ["column"] = mutant.Location.StartColumn,
                    ["status"] = mutant.Status.ToString(),
                    ["mutator"] = Text(mutant.MutatorId),
                    ["original"] = Text(mutant.OriginalText),
                    ["replacement"] = Text(mutant.ReplacementText),
                };
                foreach ((string name, Func<Mutant, JsonNode?> value) in optional)
                {
                    row[name] = value(mutant);
                }

                rows.Add((JsonNode)row);
            }

            files.Add((JsonNode)new JsonObject
            {
                ["path"] = Text(file.Path),
                ["score"] = Rounded(MutationScore.From(file.Mutants, scoringRule).Score),
                ["mutants"] = rows,
            });
        }

        var entry = new JsonObject
        {
            ["name"] = Text(project.Name),
            ["path"] = Text(project.Path),
            ["language"] = project.Language,
            ["score"] = Rounded(MutationScore.From(project.Files.SelectMany(f => f.Mutants), scoringRule).Score),
        };
        if (Coverage(project.Coverage) is { } coverage)
        {
            entry["codeCoverage"] = coverage;
        }

        if (project.Errors.Count > 0)
        {
            entry["errors"] = Strings(project.Errors);
        }

        entry["files"] = files;
        ReportFileCoverage[] gaps = [.. (project.Coverage?.Files ?? []).Where(f => f.UncoveredLines.Count + f.PartlyCoveredLines.Count > 0)];
        if (gaps.Length > 0)
        {
            entry["coverageGaps"] = new JsonArray([.. gaps.Select(f => new JsonObject
            {
                ["path"] = Text(f.Path),
                ["uncoveredLines"] = string.Join(' ', f.UncoveredLines),
                ["partlyCoveredLines"] = string.Join(' ', f.PartlyCoveredLines),
            })]);
        }

        return entry;
    }

    private static JsonObject? Coverage(ReportCoverage? coverage)
    {
        if (coverage is null)
        {
            return null;
        }

        var figures = new JsonObject();
        foreach ((string name, CoverageFigure? figure) in coverage.Figures)
        {
            figures[name.ToLowerInvariant()] = Rounded(figure?.Percent);
        }

        if (coverage.Note is { } note)
        {
            figures["note"] = Text(note);
        }

        return figures;
    }

    private static JsonObject Counts(MutationScore score) => Object([("total", score.Total), .. ReportFormats.CountFields(score)]);

    private static JsonObject NotCounted(MutationScore score) => Object(ReportFormats.NotCountedFields(score));

    private static JsonObject Object(IEnumerable<(string Name, int Count)> fields) =>
        new(fields.Select(f => KeyValuePair.Create<string, JsonNode?>(f.Name, f.Count)));

    private static JsonArray Strings(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode?)Text(v))]);

    private static double? Rounded(double? value) => value is { } v ? Math.Round(v, 2, MidpointRounding.AwayFromZero) : null;

    /// <summary>
    /// Text that TOON can hold: an unpaired surrogate, which a mutated string literal could leave behind, becomes
    /// U+FFFD, as it does in the JSON report.
    /// </summary>
    private static string? Text(string? value) =>
        value is null ? null : string.Concat(value.EnumerateRunes().Select(r => r.ToString()));
}

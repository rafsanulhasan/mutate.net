using System.Globalization;
using System.Text;
using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>
/// <c>report survivors</c> and <c>report mutant &lt;id&gt;</c>: questions answered from an existing
/// mutate-report.json, without running anything, as text or JSON. <c>report suggest-tests</c> asks a model for tests
/// that would kill the survivors (see <see cref="TestSuggestions"/>).
/// </summary>
internal static class ReportQuery
{
    /// <summary>The report read when <c>--report</c> is not given.</summary>
    public static string DefaultReportPath => Path.Combine(".mutate", "mutate-report.json");

    /// <summary>Runs a <c>report</c> subcommand.</summary>
    public static async Task<int> RunAsync(CommandLine commandLine, string commandName, TextWriter output, TextWriter error, CliHost host, CancellationToken cancellationToken)
    {
        string? subcommand = commandLine.Positionals.Count > 0 ? commandLine.Positionals[0] : null;
        if (subcommand is not ("survivors" or "mutant" or "suggest-tests"))
        {
            error.WriteLine($"Usage: {commandName} report survivors [--report <path>] [--file <glob>] [--format json|text]");
            error.WriteLine($"       {commandName} report mutant <id> [--report <path>] [--format json|text]");
            error.WriteLine($"       {commandName} report suggest-tests [--report <path>] [--file <glob>] [--mutant <id>] [--max-suggestions <n>] [--model <id>] [--output <file>] [--dry-run]");
            return CliApp.UsageError;
        }

        if (subcommand == "suggest-tests" && host.Components.MissingMessage(InstalledComponents.SuggestTests) is { } missing)
        {
            error.WriteLine(missing);
            return CliApp.Failure;
        }

        if (RunRecord.ParseFormat(commandLine.Value("--format")) is not { } format)
        {
            error.WriteLine($"Unknown format '{commandLine.Value("--format")}'. Use text or json.");
            return CliApp.UsageError;
        }

        string path = host.FullPath(commandLine.Value("--report") ?? DefaultReportPath);
        if (!File.Exists(path))
        {
            error.WriteLine($"{path} not found. Run '{commandName}' first, or pass the report with --report <path>.");
            return CliApp.Failure;
        }

        MutationReport? report;
        try
        {
            await using FileStream stream = File.OpenRead(path);
            report = await MutationReport.ReadAsync(stream, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            error.WriteLine($"{path} is not a mutate.net report: {ex.Message}");
            return CliApp.Failure;
        }

        if (report is null)
        {
            error.WriteLine($"{path} is empty.");
            return CliApp.Failure;
        }

        if (subcommand == "suggest-tests")
        {
            return await TestSuggestions.RunAsync(commandLine, path, report, output, error, format, host, cancellationToken).ConfigureAwait(false);
        }

        if (subcommand == "survivors")
        {
            Glob[] globs = [.. commandLine.Values("--file").Select(g => new Glob(g))];
            RunRecord.SurvivorRow[] rows = [.. Survivors(report, globs)];
            output.Write(format == OutputFormat.Json ? SurvivorsJson(rows) : SurvivorsText(rows, report.Projects.Count > 1));
            return CliApp.Success;
        }

        if (commandLine.Positionals.Count < 2)
        {
            error.WriteLine($"Usage: {commandName} report mutant <id>: the mutant's id (from 'report survivors' or the report) or its 32-digit key.");
            return CliApp.UsageError;
        }

        string id = commandLine.Positionals[1];
        if (Find(report, id) is not { } found)
        {
            error.WriteLine($"No mutant {id} in {path}.");
            return CliApp.Failure;
        }

        output.Write(format == OutputFormat.Json ? MutantJson(found) : MutantText(found));
        return CliApp.Success;
    }

    /// <summary>The survivors whose file (or project/file) matches one of <paramref name="globs"/>; all when none are given.</summary>
    internal static IEnumerable<RunRecord.SurvivorRow> Survivors(MutationReport report, IReadOnlyList<Glob> globs) =>
        RunRecord.Survivors(report).Where(r => globs.Count == 0 || globs.Any(g => g.IsMatch(r.File.Path) || g.IsMatch(r.Project.Name + "/" + r.File.Path)));

    /// <summary>A mutant by its run id or its key.</summary>
    internal static RunRecord.SurvivorRow? Find(MutationReport report, string id)
    {
        bool byId = int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number);
        foreach (ReportProject project in report.Projects)
        {
            foreach (ReportFile file in project.Files)
            {
                foreach (Mutant mutant in file.Mutants)
                {
                    if (byId ? mutant.Id == number : string.Equals(mutant.Key.ToString(), id, StringComparison.OrdinalIgnoreCase))
                    {
                        return new RunRecord.SurvivorRow(project, file, mutant);
                    }
                }
            }
        }

        return null;
    }

    internal static string SurvivorsText(IReadOnlyList<RunRecord.SurvivorRow> rows, bool withProject)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"{rows.Count} surviving mutant(s)");
        foreach (RunRecord.SurvivorRow row in rows)
        {
            string file = withProject ? $"{row.Project.Name}/{row.File.Path}" : row.File.Path;
            text.AppendLine(CultureInfo.InvariantCulture, $"  #{row.Mutant.Id,-5} {file}:{row.Mutant.Location.StartLine}:{row.Mutant.Location.StartColumn}  {OneLine(row.Mutant.OriginalText)} -> {OneLine(row.Mutant.ReplacementText)}  ({row.Mutant.MutatorId})");
        }

        return text.ToString();
    }

    internal static string SurvivorsJson(IReadOnlyList<RunRecord.SurvivorRow> rows)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, RunRecord.JsonOptions))
        {
            json.WriteStartObject();
            json.WriteNumber("count", rows.Count);
            json.WriteStartArray("survivors");
            foreach (RunRecord.SurvivorRow row in rows)
            {
                RunRecord.WriteSurvivor(json, row);
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + Environment.NewLine;
    }

    internal static string MutantText(RunRecord.SurvivorRow row)
    {
        Mutant mutant = row.Mutant;
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Mutant    {mutant.Id} (key {mutant.Key})");
        text.AppendLine(CultureInfo.InvariantCulture, $"Status    {mutant.Status}{(mutant.StatusReason is { } reason ? $": {reason}" : "")}{(mutant.Reused ? " (reused from an earlier run)" : "")}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Project   {row.Project.Name} ({row.Project.Path})");
        text.AppendLine(CultureInfo.InvariantCulture, $"Location  {row.File.Path}:{mutant.Location.StartLine}:{mutant.Location.StartColumn}-{mutant.Location.EndLine}:{mutant.Location.EndColumn}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Mutator   {mutant.MutatorId}: {mutant.Description}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Change    {OneLine(mutant.OriginalText)} -> {OneLine(mutant.ReplacementText)}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Tests     {(mutant.CoveringTests is { } covering ? $"{covering} covering" : "coverage not recorded")}{(mutant.KillingTest is { } killer ? $"; killed by {killer}" : "")}{(mutant.TestMilliseconds is { } ms ? string.Create(CultureInfo.InvariantCulture, $"; ran {ms:0} ms") : "")}");
        if (mutant.Origin is { } origin)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Origin    {origin}");
        }

        return text.ToString();
    }

    internal static string MutantJson(RunRecord.SurvivorRow row)
    {
        Mutant mutant = row.Mutant;
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, RunRecord.JsonOptions))
        {
            json.WriteStartObject();
            json.WriteNumber("id", mutant.Id);
            json.WriteString("key", mutant.Key.ToString());
            json.WriteString("status", mutant.Status.ToString());
            if (mutant.StatusReason is { } reason)
            {
                json.WriteString("statusReason", reason);
            }

            json.WriteString("project", row.Project.Name);
            json.WriteString("projectPath", row.Project.Path);
            json.WriteString("file", row.File.Path);
            json.WriteNumber("line", mutant.Location.StartLine);
            json.WriteNumber("column", mutant.Location.StartColumn);
            json.WriteNumber("endLine", mutant.Location.EndLine);
            json.WriteNumber("endColumn", mutant.Location.EndColumn);
            json.WriteString("mutator", mutant.MutatorId);
            json.WriteString("description", mutant.Description);
            json.WriteString("original", mutant.OriginalText);
            json.WriteString("replacement", mutant.ReplacementText);
            if (mutant.CoveringTests is { } covering)
            {
                json.WriteNumber("coveringTests", covering);
            }

            if (mutant.KillingTest is { } killer)
            {
                json.WriteString("killingTest", killer);
            }

            if (mutant.TestMilliseconds is { } ms)
            {
                json.WriteNumber("testMilliseconds", Math.Round(ms, 1));
            }

            json.WriteBoolean("reused", mutant.Reused);
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + Environment.NewLine;
    }

    /// <summary>Source text on one line, for lists: its lines trimmed and joined.</summary>
    internal static string OneLine(string text) =>
        string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()));
}

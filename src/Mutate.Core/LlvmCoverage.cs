using System.Globalization;
using System.Text.Json;

namespace MutateNet.Core;

/// <summary>Reads the counters that LLVM's compilers (rustc, Clang) put into programs, with their <c>llvm-profdata</c> and <c>llvm-cov</c>.</summary>
public static class LlvmCoverage
{
    /// <summary>What <c>llvm-cov export</c> writes.</summary>
    /// <param name="Lcov">The figures as lcov.</param>
    /// <param name="Json">The same as JSON, which has the place of each function and branch.</param>
    public sealed record Export(string Lcov, string Json);

    /// <summary>Runs the two tools.</summary>
    /// <param name="tools">The folder they are in.</param>
    /// <param name="counts">The files that the programs wrote.</param>
    /// <param name="programs">The programs or object files with the code.</param>
    /// <param name="work">A folder for files.</param>
    /// <param name="cancellationToken">Stops the tools.</param>
    public static async Task<Export> ExportAsync(string tools, IEnumerable<string> counts, IEnumerable<string> programs, string work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(counts);
        ArgumentNullException.ThrowIfNull(programs);
        await OffContext.Leave();
        string merged = Path.Combine(work, "counts.profdata");
        string list = Path.Combine(work, "counts.txt");
        string arguments = Path.Combine(work, "programs.txt");
        await File.WriteAllLinesAsync(list, counts, cancellationToken);
        await File.WriteAllLinesAsync(arguments, programs.Select(p => $"\"--object\" \"{p.Replace('\\', '/')}\""), cancellationToken);
        await RunAsync("llvm-profdata", "merge", "-sparse", "--failure-mode=all", $"--input-files={list}", "-o", merged);
        Task<string> lcov = RunAsync("llvm-cov", "export", "--format=lcov", $"--instr-profile={merged}", "@" + arguments);
        string json = await RunAsync("llvm-cov", "export", $"--instr-profile={merged}", "@" + arguments);
        return new Export(await lcov, json);

        async Task<string> RunAsync(string tool, params string[] given)
        {
            ProcessResult result = await ProcessRunner.RunAsync(Tool(tools, tool), given, work, null, null, cancellationToken);
            return result.ExitCode == 0 ? result.Output : throw new InvalidOperationException($"{tool} failed: {result.Error.Trim()}");
        }
    }

    /// <summary>The path of one of the tools.</summary>
    public static string Tool(string folder, string name) => Path.Combine(folder, Platform.Executable(name, OperatingSystem.IsWindows()));

    /// <summary>
    /// Adds the figures. A generic function or a template is in the output once for each set of types: its lines, branches and
    /// functions are covered when one of them ran. A function is told by its place.
    /// </summary>
    /// <param name="export">What the tools wrote.</param>
    /// <param name="fileOf">The name of a file in the report, or null when it is not reported.</param>
    /// <param name="isLeftOut">Whether a line of a file is not reported.</param>
    /// <param name="coverage">Where the figures go.</param>
    public static void Read(Export export, Func<string, string?> fileOf, Func<string, int, bool> isLeftOut, CodeCoverage coverage)
    {
        ArgumentNullException.ThrowIfNull(export);
        ArgumentNullException.ThrowIfNull(fileOf);
        ArgumentNullException.ThrowIfNull(isLeftOut);
        ArgumentNullException.ThrowIfNull(coverage);
        using JsonDocument json = JsonDocument.Parse(export.Json);
        JsonElement data = json.RootElement.GetProperty("data")[0];
        Dictionary<(string File, int Line), int> copies = Copies(data, fileOf);
        ReadFunctions(data, fileOf, isLeftOut, coverage);
        string? file = null;
        var branches = new List<(int Line, bool Ran)>();
        foreach (string line in export.Lcov.Split('\n', StringSplitOptions.TrimEntries))
        {
            string[] record = line.Split(':', 2);
            if (line == "end_of_record" && file is not null)
            {
                foreach (IGrouping<int, (int Line, bool Ran)> ways in branches.GroupBy(b => b.Line))
                {
                    // The copies of a line follow each other, each with the same branches.
                    int count = ways.Count();
                    int copy = copies.GetValueOrDefault((file, ways.Key), 1);
                    int each = count % copy == 0 ? count / copy : count;
                    foreach ((int way, bool ran) in ways.Select((b, i) => (i % each, b.Ran)))
                    {
                        coverage.AddBranch(file, way.ToString(CultureInfo.InvariantCulture), ways.Key, ran);
                    }
                }
            }
            else if (record is ["SF", { } path])
            {
                file = fileOf(path);
                branches.Clear();
            }
            else if (file is not null && record.Length == 2 && record[1].Split(',') is [{ } first, .., { } last] values)
            {
                switch (record[0])
                {
                    case "DA" when !isLeftOut(file, Number(first)):
                        coverage.AddLine(file, Number(first), values[1] != "0");
                        break;
                    case "BRDA" when !isLeftOut(file, Number(first)):
                        branches.Add((Number(first), last is not ("0" or "-")));
                        break;
                }
            }
        }

        static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);
    }

    private static void ReadFunctions(JsonElement data, Func<string, string?> fileOf, Func<string, int, bool> isLeftOut, CodeCoverage coverage)
    {
        foreach (JsonElement function in data.TryGetProperty("functions", out JsonElement functions) ? functions.EnumerateArray() : [])
        {
            // The first region is the whole body: line, column, last line, last column, ...
            int[] place = [.. function.GetProperty("regions")[0].EnumerateArray().Take(3).Select(n => n.GetInt32())];
            if (fileOf(function.GetProperty("filenames")[0].GetString()!) is not { } file || isLeftOut(file, place[0]))
            {
                continue;
            }

            string name = string.Create(CultureInfo.InvariantCulture, $"{place[0]}:{place[1]}");
            bool ran = function.GetProperty("count").GetInt64() > 0;
            coverage.AddMethod(file, name, ran);
            if (place[0] == place[2])
            {
                // A closure or lambda within a line: the statement around it runs without it.
                coverage.AddPart(file, name, place[0], ran);
            }
        }
    }

    /// <summary>How often each line's branches are in the output: the places of the branches repeat.</summary>
    private static Dictionary<(string File, int Line), int> Copies(JsonElement data, Func<string, string?> fileOf)
    {
        // Branches of a macro count where it is used.
        return data.GetProperty("files").EnumerateArray()
            .SelectMany(file => fileOf(file.GetProperty("filename").GetString()!) is { } name
                ? Branches(name, file, null).Concat(file.GetProperty("expansions").EnumerateArray().SelectMany(e => Branches(name, e, e.GetProperty("source_region"))))
                : Enumerable.Empty<((string File, int Line) Line, string Place)>())
            .GroupBy(b => b.Line, b => b.Place)
            .ToDictionary(places => places.Key, places => Math.DivRem(places.Count(), places.Distinct(StringComparer.Ordinal).Count()) is (var copies, 0) ? copies : 1);

        // A branch has the place of its condition, and in a macro also that of the use.
        static IEnumerable<((string File, int Line) Line, string Place)> Branches(string name, JsonElement from, JsonElement? use) =>
            from.TryGetProperty("branches", out JsonElement branches)
                ? branches.EnumerateArray().Select(branch => (
                    (name, (use ?? branch)[0].GetInt32()),
                    string.Join(',', branch.EnumerateArray().Take(4).Concat(use?.EnumerateArray().Take(2) ?? []).Select(n => n.GetRawText()))))
                : Enumerable.Empty<((string File, int Line) Line, string Place)>();
    }
}

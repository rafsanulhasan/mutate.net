using System.Globalization;
using System.Text.Json;

namespace MutateNet.Core;

/// <summary>Reads the counters that LLVM's compilers (rustc, Clang) put into programs, with their <c>llvm-profdata</c> and <c>llvm-cov</c>.</summary>
public static class LlvmCoverage
{
    /// <summary>What <c>llvm-cov export</c> writes.</summary>
    /// <param name="Lcov">The figures as lcov.</param>
    /// <param name="Json">The same as JSON, which has the place of each branch; null when not asked for.</param>
    public sealed record Export(string Lcov, string? Json);

    /// <summary>Runs the two tools.</summary>
    /// <param name="tools">The folder they are in.</param>
    /// <param name="counts">The files that the programs wrote.</param>
    /// <param name="programs">The programs or object files with the code.</param>
    /// <param name="branches">Whether branches are wanted.</param>
    /// <param name="work">A folder for files.</param>
    /// <param name="cancellationToken">Stops the tools.</param>
    public static async Task<Export> ExportAsync(string tools, IEnumerable<string> counts, IEnumerable<string> programs, bool branches, string work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(counts);
        ArgumentNullException.ThrowIfNull(programs);
        string merged = Path.Combine(work, "counts.profdata");
        string list = Path.Combine(work, "counts.txt");
        string arguments = Path.Combine(work, "programs.txt");
        await File.WriteAllLinesAsync(list, counts, cancellationToken).ConfigureAwait(false);
        await File.WriteAllLinesAsync(arguments, programs.Select(p => $"\"--object\" \"{p.Replace('\\', '/')}\""), cancellationToken).ConfigureAwait(false);
        await RunAsync("llvm-profdata", "merge", "-sparse", "--failure-mode=all", $"--input-files={list}", "-o", merged).ConfigureAwait(false);
        Task<string> lcov = RunAsync("llvm-cov", "export", "--format=lcov", $"--instr-profile={merged}", "@" + arguments);
        string? json = branches ? await RunAsync("llvm-cov", "export", "--skip-functions", $"--instr-profile={merged}", "@" + arguments).ConfigureAwait(false) : null;
        return new Export(await lcov.ConfigureAwait(false), json);

        async Task<string> RunAsync(string tool, params string[] given)
        {
            ProcessResult result = await ProcessRunner.RunAsync(Tool(tools, tool), given, work, null, null, cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 ? result.Output : throw new InvalidOperationException($"{tool} failed: {result.Error.Trim()}");
        }
    }

    /// <summary>The path of one of the tools.</summary>
    public static string Tool(string folder, string name) => Path.Combine(folder, Platform.Executable(name, OperatingSystem.IsWindows()));

    /// <summary>
    /// Adds the figures. A generic function or a template is in the output once for each set of types: its lines, branches and
    /// functions are covered when one of them ran. A function is told by its line.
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
        Dictionary<(string File, int Line), int> copies = export.Json is null ? [] : Copies(export.Json, fileOf);
        string? file = null;
        var functions = new Dictionary<string, int>(StringComparer.Ordinal);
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
                functions.Clear();
                branches.Clear();
            }
            else if (file is not null && record.Length == 2 && record[1].Split(',') is [{ } first, .., { } last] values)
            {
                switch (record[0])
                {
                    case "FN":
                        functions[record[1][(first.Length + 1)..]] = Number(first);
                        break;
                    case "FNDA" when functions.TryGetValue(record[1][(first.Length + 1)..], out int at) && !isLeftOut(file, at):
                        coverage.AddMethod(file, at.ToString(CultureInfo.InvariantCulture), first != "0");
                        break;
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

    /// <summary>How often each line's branches are in the output: the places of the branches repeat.</summary>
    private static Dictionary<(string File, int Line), int> Copies(string json, Func<string, string?> fileOf)
    {
        var all = new Dictionary<(string File, int Line), (int Count, HashSet<string> Places)>();
        using JsonDocument document = JsonDocument.Parse(json);
        foreach (JsonElement file in document.RootElement.GetProperty("data")[0].GetProperty("files").EnumerateArray())
        {
            if (fileOf(file.GetProperty("filename").GetString()!) is not { } name)
            {
                continue;
            }

            Add(name, file, null);
            foreach (JsonElement expansion in file.GetProperty("expansions").EnumerateArray())
            {
                // Branches of a macro count where it is used.
                Add(name, expansion, expansion.GetProperty("source_region"));
            }
        }

        return all.ToDictionary(p => p.Key, p => p.Value.Count % p.Value.Places.Count == 0 ? p.Value.Count / p.Value.Places.Count : 1);

        void Add(string name, JsonElement from, JsonElement? use)
        {
            if (!from.TryGetProperty("branches", out JsonElement branches))
            {
                return;
            }

            foreach (JsonElement branch in branches.EnumerateArray())
            {
                (string File, int Line) key = (name, (use ?? branch)[0].GetInt32());
                if (!all.TryGetValue(key, out (int Count, HashSet<string> Places) known))
                {
                    known = (0, []);
                }

                known.Places.Add(string.Join(',', branch.EnumerateArray().Take(4).Concat(use?.EnumerateArray().Take(2) ?? []).Select(n => n.GetRawText())));
                all[key] = (known.Count + 1, known.Places);
            }
        }
    }
}

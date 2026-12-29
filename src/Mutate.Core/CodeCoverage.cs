using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MutateNet.Core;

/// <summary>How much of something the tests ran: lines, branches or methods.</summary>
/// <param name="Covered">How many of them ran at least once.</param>
/// <param name="Total">How many there are.</param>
public sealed record CoverageFigure(int Covered, int Total)
{
    /// <summary>The covered share in percent, rounded to two decimals; null when there is nothing to cover.</summary>
    public double? Percent => Total == 0 ? null : Math.Round(100.0 * Covered / Total, 2);

    /// <summary>The sum of the figures that were measured; null when none was.</summary>
    public static CoverageFigure? Sum(IEnumerable<CoverageFigure?> figures)
    {
        CoverageFigure[] measured = [.. figures.OfType<CoverageFigure>()];
        return measured.Length == 0 ? null : new CoverageFigure(measured.Sum(f => f.Covered), measured.Sum(f => f.Total));
    }
}

/// <summary>
/// The code coverage of the original code, over all the tests of the run: lines, branches and methods, as coverage tools
/// report them. It says what the tests run; the mutation score says what they check. A figure is null when it was not measured.
/// </summary>
public sealed record ReportCoverage
{
    /// <summary>The lines with code.</summary>
    public CoverageFigure? Lines { get; init; }

    /// <summary>The ways each condition can go.</summary>
    public CoverageFigure? Branches { get; init; }

    /// <summary>The methods (or functions) with code.</summary>
    public CoverageFigure? Methods { get; init; }

    /// <summary>Why a figure is missing; null when none is.</summary>
    public string? Note { get; init; }

    /// <summary>Each file's figures, for a project. Files without mutants are here too.</summary>
    public IReadOnlyList<ReportFileCoverage>? Files { get; init; }

    /// <summary>True when at least one figure was measured.</summary>
    [JsonIgnore]
    public bool Measured => Lines is not null || Branches is not null || Methods is not null;

    /// <summary>The figures by name, in the order the reports show them.</summary>
    [JsonIgnore]
    public IReadOnlyList<(string Name, CoverageFigure? Figure)> Figures => [("Lines", Lines), ("Branches", Branches), ("Methods", Methods)];

    /// <summary>A report's figures: those of its projects added up. Null when no project has any.</summary>
    public static ReportCoverage? Sum(IEnumerable<ReportProject> projects)
    {
        ArgumentNullException.ThrowIfNull(projects);
        (string Name, ReportCoverage Coverage)[] all = [.. projects.Where(p => p.Coverage is not null).Select(p => (p.Name, p.Coverage!))];
        if (all.Length == 0)
        {
            return null;
        }

        string[] notes = [.. all.Where(p => p.Coverage.Note is not null).Select(p => all.Length == 1 ? p.Coverage.Note! : $"{p.Name}: {p.Coverage.Note}")];
        return new ReportCoverage
        {
            Lines = CoverageFigure.Sum(all.Select(p => p.Coverage.Lines)),
            Branches = CoverageFigure.Sum(all.Select(p => p.Coverage.Branches)),
            Methods = CoverageFigure.Sum(all.Select(p => p.Coverage.Methods)),
            Note = notes.Length > 0 ? string.Join(" ", notes) : null,
        };
    }

    /// <summary>The figures on one line: "lines 91.2% (310/340) · branches 84.0% (42/50) · methods 95.0% (57/60)".</summary>
    public string Text() => string.Join(" · ", Figures.Select(f => $"{f.Name.ToLowerInvariant()} {Describe(f.Figure)}"));

    /// <summary>One figure as text: "91.2% (310/340)", "none" when there is nothing to cover, "not measured" without a figure.</summary>
    public static string Describe(CoverageFigure? figure) => figure switch
    {
        null => "not measured",
        { Total: 0 } => "none",
        _ => string.Create(CultureInfo.InvariantCulture, $"{100.0 * figure.Covered / figure.Total:0.0}% ({figure.Covered}/{figure.Total})"),
    };
}

/// <summary>The code coverage of one file.</summary>
/// <param name="Path">The file, relative to the project as in <see cref="ReportFile.Path"/>.</param>
/// <param name="Lines">Its lines with code.</param>
/// <param name="Branches">Its branches.</param>
/// <param name="Methods">Its methods.</param>
/// <param name="UncoveredLines">The lines with code that no test ran, as ranges such as <c>12-15</c>.</param>
/// <param name="PartlyCoveredLines">The lines that ran, but not in every branch or without a lambda in them, as ranges.</param>
public sealed record ReportFileCoverage(
    string Path,
    CoverageFigure? Lines,
    CoverageFigure? Branches,
    CoverageFigure? Methods,
    IReadOnlyList<string> UncoveredLines,
    IReadOnlyList<string> PartlyCoveredLines)
{
    /// <summary>The line numbers that ranges such as <c>12-15</c> stand for.</summary>
    public static IReadOnlySet<int> Expand(IEnumerable<string> ranges)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        var lines = new HashSet<int>();
        foreach (string range in ranges)
        {
            string[] ends = range.Split('-');
            if (int.TryParse(ends[0], CultureInfo.InvariantCulture, out int first) && int.TryParse(ends[^1], CultureInfo.InvariantCulture, out int last))
            {
                lines.UnionWith(Enumerable.Range(first, Math.Max(0, last - first + 1)));
            }
        }

        return lines;
    }
}

/// <summary>
/// Collects what tests ran, from one or more measurements of the same project. A line, branch or method that several
/// measurements name is one, and it is covered when any of them covered it.
/// </summary>
public sealed class CodeCoverage
{
    private readonly SortedDictionary<string, FileData> _files = new(StringComparer.Ordinal);
    private readonly List<string> _notes = [];

    /// <summary>False when the measurement cannot tell branches; the report then has no figure for them.</summary>
    public bool HasBranches { get; set; } = true;

    /// <summary>False when the measurement cannot tell methods.</summary>
    public bool HasMethods { get; set; } = true;

    /// <summary>True when nothing was collected.</summary>
    public bool IsEmpty => _files.Count == 0;

    /// <summary>Coverage without any figure, only why.</summary>
    public static CodeCoverage NotMeasured(string why)
    {
        var coverage = new CodeCoverage();
        coverage.AddNote(why);
        return coverage;
    }

    /// <summary>
    /// Reads what the engines and scripts of the other languages write:
    /// <c>{"note": "...", "branches": false, "files": {"a.go": {"lines": [[3, 1]], "branches": [["3:0", 3, 0]], "methods": [["Add:3", 1]], "parts": [["func:3:9", 3, 0]]}}}</c>.
    /// The last number is 1 for what ran. <c>parts</c> are functions within a line. <c>note</c> is optional; <c>branches</c> and <c>methods</c> next to <c>files</c> are false when they cannot be told.
    /// </summary>
    /// <param name="json">The text.</param>
    /// <param name="only">The files to keep; null for all.</param>
    public static CodeCoverage Parse(string json, IReadOnlySet<string>? only = null)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        var coverage = new CodeCoverage { HasBranches = Has("branches"), HasMethods = Has("methods") };
        if (root.TryGetProperty("note", out JsonElement note) && note.GetString() is { Length: > 0 } text)
        {
            coverage.AddNote(text);
        }

        foreach (JsonProperty file in root.GetProperty("files").EnumerateObject().Where(f => only?.Contains(f.Name) ?? true))
        {
            foreach (JsonElement line in Items(file, "lines"))
            {
                coverage.AddLine(file.Name, line[0].GetInt32(), line[1].GetInt32() > 0);
            }

            foreach (JsonElement branch in Items(file, "branches"))
            {
                coverage.AddBranch(file.Name, branch[0].GetString()!, branch[1].GetInt32(), branch[2].GetInt32() > 0);
            }

            foreach (JsonElement method in Items(file, "methods"))
            {
                coverage.AddMethod(file.Name, method[0].GetString()!, method[1].GetInt32() > 0);
            }

            foreach (JsonElement part in Items(file, "parts"))
            {
                coverage.AddPart(file.Name, part[0].GetString()!, part[1].GetInt32(), part[2].GetInt32() > 0);
            }
        }

        return coverage;

        bool Has(string kind) => !root.TryGetProperty(kind, out JsonElement value) || value.GetBoolean();
        static IEnumerable<JsonElement> Items(JsonProperty file, string kind) => file.Value.TryGetProperty(kind, out JsonElement items) ? items.EnumerateArray() : [];
    }

    /// <summary>Says why something is missing.</summary>
    public void AddNote(string note)
    {
        if (!_notes.Contains(note, StringComparer.Ordinal))
        {
            _notes.Add(note);
        }
    }

    /// <summary>Records a line with code.</summary>
    public void AddLine(string file, int line, bool covered) => Add(File(file).Lines, line, covered);

    /// <summary>Records one way a condition can go. <paramref name="branch"/> tells it from the others of the file.</summary>
    public void AddBranch(string file, string branch, int line, bool covered) => Add(File(file).Branches, (line, branch), covered);

    /// <summary>Records a method. <paramref name="method"/> tells it from the others of the file.</summary>
    public void AddMethod(string file, string method, bool covered) => Add(File(file).Methods, method, covered);

    /// <summary>
    /// Records a function that is written within a line, such as a lambda. When it never ran, the line is covered only partly, though the
    /// statement around it ran. <paramref name="part"/> tells it from the others of the file.
    /// </summary>
    public void AddPart(string file, string part, int line, bool covered) => Add(File(file).Parts, (line, part), covered);

    /// <summary>Adds another measurement of the same project.</summary>
    public void Merge(CodeCoverage other)
    {
        ArgumentNullException.ThrowIfNull(other);
        HasBranches &= other.HasBranches;
        HasMethods &= other.HasMethods;
        other._notes.ForEach(AddNote);
        foreach ((string path, FileData data) in other._files)
        {
            foreach ((int line, bool covered) in data.Lines)
            {
                AddLine(path, line, covered);
            }

            foreach (((int line, string branch), bool covered) in data.Branches)
            {
                AddBranch(path, branch, line, covered);
            }

            foreach ((string method, bool covered) in data.Methods)
            {
                AddMethod(path, method, covered);
            }

            foreach (((int line, string part), bool covered) in data.Parts)
            {
                AddPart(path, part, line, covered);
            }
        }
    }

    /// <summary>The figures for the report. Without any file, only the note.</summary>
    public ReportCoverage ToReport()
    {
        string? note = _notes.Count > 0 ? string.Join(" ", _notes) : null;
        if (IsEmpty)
        {
            return new ReportCoverage { Note = note ?? "No code was found to measure." };
        }

        ReportFileCoverage[] files = [.. _files.Select(f => ToReport(f.Key, f.Value))];
        return new ReportCoverage
        {
            Lines = CoverageFigure.Sum(files.Select(f => f.Lines)),
            Branches = CoverageFigure.Sum(files.Select(f => f.Branches)),
            Methods = CoverageFigure.Sum(files.Select(f => f.Methods)),
            Note = note,
            Files = files,
        };
    }

    private ReportFileCoverage ToReport(string path, FileData data) => new(
        path,
        Figure(data.Lines.Values),
        HasBranches ? Figure(data.Branches.Values) : null,
        HasMethods ? Figure(data.Methods.Values) : null,
        Ranges(data.Lines.Where(l => !l.Value).Select(l => l.Key)),
        Ranges((HasBranches ? data.Branches.Where(b => !b.Value).Select(b => b.Key.Line) : [])
            .Concat(data.Parts.Where(p => !p.Value).Select(p => p.Key.Line))
            .Where(l => data.Lines.GetValueOrDefault(l))));

    private static CoverageFigure Figure(IReadOnlyCollection<bool> covered) => new(covered.Count(c => c), covered.Count);

    /// <summary>Line numbers as ranges: 3, 4, 5, 9 becomes "3-5", "9".</summary>
    internal static IReadOnlyList<string> Ranges(IEnumerable<int> lines)
    {
        var ranges = new List<string>();
        int first = 0, last = 0;
        void Close()
        {
            if (first > 0)
            {
                ranges.Add(string.Create(CultureInfo.InvariantCulture, $"{first}{(last > first ? "-" + last.ToString(CultureInfo.InvariantCulture) : "")}"));
            }
        }

        foreach (int line in lines.Distinct().Order())
        {
            if (line != last + 1 || first == 0)
            {
                Close();
                first = line;
            }

            last = line;
        }

        Close();
        return ranges;
    }

    private FileData File(string path)
    {
        if (!_files.TryGetValue(path, out FileData? data))
        {
            _files[path] = data = new FileData();
        }

        return data;
    }

    private static void Add<TKey>(Dictionary<TKey, bool> items, TKey key, bool covered)
        where TKey : notnull => items[key] = covered || items.GetValueOrDefault(key);

    private sealed class FileData
    {
        public Dictionary<int, bool> Lines { get; } = [];

        public Dictionary<(int Line, string Branch), bool> Branches { get; } = [];

        public Dictionary<string, bool> Methods { get; } = new(StringComparer.Ordinal);

        public Dictionary<(int Line, string Part), bool> Parts { get; } = [];
    }
}

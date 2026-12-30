using System.Globalization;

namespace MutateNet.Core;

/// <summary>
/// The report as a PDF (A4) to print, archive or attach: the score against the thresholds, every outcome, a table of
/// the files, and each undetected mutant (survived or not covered) with the code before and after. Killed mutants are
/// only counted; the HTML and JSON reports list them.
/// </summary>
public static class PdfReport
{
    /// <summary>The file name the reporter writes.</summary>
    public const string FileName = "mutate-report.pdf";

    /// <summary>
    /// Writes the PDF. <paramref name="readSource"/> returns a file's text by its path in the report (null when it
    /// cannot be read; a mutant then shows only the code it changes, not the whole line).
    /// <paramref name="thresholds"/> defaults to the report's own.
    /// </summary>
    public static void Write(MutationReport report, Stream stream, Func<ReportProject, string, string?> readSource, MutationThresholds? thresholds = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(readSource);
        new Layout(report, ReportFormats.ThresholdsFor(report, thresholds), readSource).Write(stream);
    }

    /// <summary>
    /// The lines a mutant changes, before and after. Whole source lines when <paramref name="lines"/> has the
    /// original code at the mutant's location, else just the original and the replacement. The indentation of the
    /// original is removed from both.
    /// </summary>
    internal static (string[] Before, string[] After) Change(Mutant mutant, string[]? lines)
    {
        string before = mutant.OriginalText.ReplaceLineEndings("\n");
        string after = mutant.ReplacementText.ReplaceLineEndings("\n");
        SourceLocation at = mutant.Location;
        if (lines is not null && at.StartLine >= 1 && at.StartLine <= at.EndLine && at.EndLine <= lines.Length
            && at.StartColumn >= 1 && at.StartColumn <= lines[at.StartLine - 1].Length + 1
            && at.EndColumn >= 1 && at.EndColumn <= lines[at.EndLine - 1].Length + 1)
        {
            string whole = string.Join('\n', lines[(at.StartLine - 1)..at.EndLine]);
            string prefix = lines[at.StartLine - 1][..(at.StartColumn - 1)];
            string suffix = lines[at.EndLine - 1][(at.EndColumn - 1)..];
            if (whole == prefix + before + suffix)
            {
                (before, after) = (whole, prefix + after + suffix);
            }
        }

        string[] old = before.Split('\n'), changed = after.Split('\n');
        int indent = old.Where(l => !l.All(char.IsWhiteSpace)).Select(l => l.Length - l.TrimStart(' ', '\t').Length).DefaultIfEmpty(0).Min();
        return ([.. old.Select(Dedent)], [.. changed.Select(Dedent)]);

        // Generated replacements are not always indented like the code around them, so a line may have less to remove.
        string Dedent(string line) => line[Math.Min(indent, line.Length - line.TrimStart(' ', '\t').Length)..].TrimEnd();
    }

    private sealed class Layout
    {
        private const double Margin = 48;
        private const double Right = PdfDocument.Width - Margin;
        private const double Content = Right - Margin;

        /// <summary>The end of the content, 56 points above the page's: on a half point, as every position is.</summary>
        private const double Bottom = 785.5;
        private const double CodeSize = 8.5;
        private const double CodeLine = 11.5;

        /// <summary>The most lines shown for each side of a change; a removed method body could fill pages.</summary>
        private const int MaxCodeLines = 12;

        private static readonly CultureInfo s_invariant = CultureInfo.InvariantCulture;
        private static readonly PdfColor s_text = new(0x1f, 0x23, 0x28);
        private static readonly PdfColor s_muted = new(0x65, 0x6d, 0x76);
        private static readonly PdfColor s_rule = new(0xd8, 0xd8, 0xd4);
        private static readonly PdfColor s_good = new(0x1a, 0x7f, 0x37);
        private static readonly PdfColor s_warning = new(0x9a, 0x67, 0x00);
        private static readonly PdfColor s_danger = new(0xcf, 0x22, 0x2e);
        private static readonly PdfColor s_uncovered = new(0x6e, 0x77, 0x81);
        private static readonly PdfColor s_removed = new(0xff, 0xeb, 0xe9);
        private static readonly PdfColor s_added = new(0xda, 0xfb, 0xe1);

        private readonly MutationReport _report;
        private readonly MutationThresholds _thresholds;
        private readonly Func<ReportProject, string, string?> _readSource;
        private readonly PdfDocument _document;
        private PdfPage _page;
        private double _y = Margin;

        public Layout(MutationReport report, MutationThresholds thresholds, Func<ReportProject, string, string?> readSource)
        {
            _report = report;
            _thresholds = thresholds;
            _readSource = readSource;
            _document = new PdfDocument
            {
                Title = "Mutation report: " + string.Join(", ", report.Projects.Select(p => p.Name)),
                Producer = "mutate.net " + report.ToolVersion,
                CreatedAt = report.EndedAt,
            };
            _page = _document.AddPage();
        }

        public void Write(Stream stream)
        {
            Summary();
            Files();
            Undetected();
            Footers();
            _document.Save(stream);
        }

        private void Summary()
        {
            _document.AddBookmark("Summary", _page, 0, 0);
            MutationScore score = _report.Score;
            _y += 14;
            Text(Margin, "Mutation report", PdfFont.Bold, 20, s_text);
            _y += 17;
            Paragraph(string.Join(", ", _report.Projects.Select(p => p.Name)), PdfFont.Bold, 10, s_text);
            Paragraph(string.Create(s_invariant, $"mutate.net {_report.ToolVersion} · {_report.StartedAt.ToUniversalTime():yyyy-MM-dd HH:mm} UTC · {(_report.EndedAt - _report.StartedAt).TotalSeconds:0.0} s"), PdfFont.Regular, 9, s_muted);

            _y += 26;
            double third = Content / 3;
            Figure(Margin, "Mutation score", ReportFormats.Percent(score.Score), ScoreColor(score.Score));
            Figure(Margin + third, "Covered code", ReportFormats.Percent(score.CoveredScore), ScoreColor(score.CoveredScore, breaks: false));
            Figure(Margin + 2 * third, "Mutants", score.Total.ToString(s_invariant), s_text);
            _y += 32;
            Paragraph($"Score {ReportFormats.VerdictText(score.Score, _thresholds)}. Thresholds: {ReportFormats.ThresholdsText(_thresholds)}{ReportFormats.UnconfirmedNote(score)}.", PdfFont.Regular, 9.5, s_text);

            _y += 6;
            Bar(Margin, _y, Content, 14, score);
            _y += 30;
            Legend(score);
            if (_report.Coverage is { } coverage)
            {
                Paragraph($"Code coverage: {(coverage.Measured ? coverage.Text() : "not measured")}.{(coverage.Note is { } note ? " " + note : "")}", PdfFont.Regular, 9.5, s_text);
            }

            if (_report.Incomplete)
            {
                Paragraph($"Incomplete run: {_report.IncompleteReason} The score covers only the mutants that were tested.", PdfFont.Bold, 9.5, s_warning);
            }

            if (ReportFormats.StaticLine(_report.Projects.SelectMany(p => p.Files.SelectMany(f => f.Mutants))) is { } statics)
            {
                Paragraph(statics + ".", PdfFont.Regular, 9.5, s_text);
            }

            if (_report.FlakyTests is { Count: > 0 } flaky)
            {
                Paragraph("Flaky tests (they fail on the original code too): " + string.Join(", ", flaky), PdfFont.Regular, 9.5, s_warning);
            }

            if (_report.Audit is { } audit)
            {
                Paragraph("Audit: " + audit.Summary, PdfFont.Regular, 9.5, audit.Findings.Any() ? s_warning : s_text);
                foreach (AuditedMutant mutant in audit.Findings)
                {
                    Paragraph(ReportFormats.AuditLine(mutant), PdfFont.Regular, 9.5, s_warning);
                }
            }

            foreach (ReportProject project in _report.Projects)
            {
                foreach (string error in project.Errors)
                {
                    Paragraph($"{project.Name} failed: {error}", PdfFont.Regular, 9.5, s_danger);
                }
            }
        }

        private void Figure(double x, string label, string value, PdfColor color)
        {
            _page.Text(x, _y, value, PdfFont.Bold, 24, color);
            _page.Text(x, _y + 14, label, PdfFont.Regular, 9, s_muted);
        }

        private void Legend(MutationScore score)
        {
            double x = Margin;
            foreach ((string label, int count, string kind) in ReportFormats.Outcomes(score))
            {
                string text = string.Create(s_invariant, $"{label} {count} ({ReportFormats.Share(score, count)})");
                double width = 12 + PdfDocument.Measure(text, PdfFont.Regular, 9) + 14;
                if (x + width - 14 > Right)
                {
                    x = Margin;
                    _y += 14;
                }

                _page.Fill(x, _y - 7, 8, 8, OutcomeColor(kind));
                _page.Text(x + 12, _y, text, PdfFont.Regular, 9, s_text);
                x += width;
            }

            _y += 18;
            Paragraph("Not counted as mutants: " + ReportFormats.NotCountedLine(score) + ".", PdfFont.Regular, 9.5, s_text);
        }

        private void Files()
        {
            Heading("Files", level: 0);
            foreach (ReportProject project in _report.Projects)
            {
                Ensure(60);
                _y += 14;
                Text(Margin, PdfText.Fit(project.Name, PdfFont.Bold, 10, Content), PdfFont.Bold, 10, s_text);
                if (project.Coverage is { Measured: true } coverage)
                {
                    _y += 12;
                    Text(Margin, "Code coverage: " + coverage.Text(), PdfFont.Regular, 8.5, s_muted);
                }

                _y += 6;
                FileHeader();
                if (project.Files.Count == 0)
                {
                    _y += 14;
                    Text(Margin, "No mutants.", PdfFont.Regular, 9, s_muted);
                }

                foreach (ReportFile file in project.Files)
                {
                    if (Ensure(16))
                    {
                        FileHeader();
                    }

                    MutationScore score = MutationScore.From(file.Mutants, _report.Score.ScoringRule);
                    _y += 13;
                    Text(Margin, PdfText.FitEnd(file.Path, PdfFont.Regular, 9, 226), PdfFont.Regular, 9, s_text);
                    Bar(284, _y - 7, 92, 8, score);
                    RightText(416, ReportFormats.Percent(score.Score), PdfFont.Bold, ScoreColor(score.Score, breaks: false));
                    RightText(460, Count(score.Detected), PdfFont.Regular, s_text);
                    RightText(501, Count(score.Survived), PdfFont.Regular, s_text);
                    RightText(Right, Count(score.NoCoverage), PdfFont.Regular, s_text);
                    _y += 3;
                }

                _y += 6;
            }
        }

        private void FileHeader()
        {
            _y += 11;
            Text(Margin, "File", PdfFont.Regular, 8, s_muted);
            Text(284, "Outcomes", PdfFont.Regular, 8, s_muted);
            RightText(416, "Score", PdfFont.Regular, s_muted, 8);
            RightText(460, "Killed", PdfFont.Regular, s_muted, 8);
            RightText(501, "Survived", PdfFont.Regular, s_muted, 8);
            RightText(Right, "Uncovered", PdfFont.Regular, s_muted, 8);
            _y += 4;
            _page.Fill(Margin, _y, Content, 0.6, s_rule);
        }

        private void Undetected()
        {
            int total = _report.Score.Survived + _report.Score.NoCoverage;
            Heading(string.Create(s_invariant, $"Undetected mutants ({total})"), level: 0);
            if (total == 0)
            {
                Paragraph("None: the tests found every mutant.", PdfFont.Regular, 9.5, s_text);
                return;
            }

            Paragraph("No test failed with these changes (survived), or no test runs the code (no coverage).", PdfFont.Regular, 9.5, s_muted);
            foreach (ReportProject project in _report.Projects)
            {
                foreach (ReportFile file in project.Files)
                {
                    Mutant[] mutants = [.. file.Mutants
                        .Where(m => m.Status is MutantStatus.Survived or MutantStatus.NoCoverage)
                        .OrderBy(m => m.Location.StartLine).ThenBy(m => m.Location.StartColumn).ThenBy(m => m.Id)];
                    if (mutants.Length == 0)
                    {
                        continue;
                    }

                    string[]? lines = _readSource(project, file.Path)?.ReplaceLineEndings("\n").Split('\n');
                    string path = _report.Projects.Count > 1 ? $"{project.Name}: {file.Path}" : file.Path;
                    for (int i = 0; i < mutants.Length; i++)
                    {
                        (string[] before, string[] after) = Change(mutants[i], lines);
                        List<CodeRow> removed = Wrap(before), added = Wrap(after);
                        double height = 32 + CodeLine * (removed.Count + added.Count);
                        if (i == 0)
                        {
                            Ensure(height + 34);
                            _y += 22;
                            _document.AddBookmark(path, _page, _y - 16, 1);
                            Text(Margin, PdfText.FitEnd(path, PdfFont.Bold, 10.5, Content), PdfFont.Bold, 10.5, s_text);
                            _y += 5;
                            _page.Fill(Margin, _y, Content, 0.6, s_rule);
                        }
                        else if (Ensure(height))
                        {
                            _y += 10;
                            Text(Margin, PdfText.FitEnd(path, PdfFont.Regular, 9, Content - 60) + " (continued)", PdfFont.Regular, 9, s_muted);
                        }

                        Entry(mutants[i], removed, added);
                    }
                }
            }
        }

        private void Entry(Mutant mutant, List<CodeRow> removed, List<CodeRow> added)
        {
            bool survived = mutant.Status == MutantStatus.Survived;
            string status = ReportFormats.Label(mutant.Status);
            _y += 17;
            Text(Margin, status, PdfFont.Bold, 9, survived ? s_danger : s_uncovered);
            string tests = survived && mutant.CoveringTests is { } covering ? string.Create(s_invariant, $" · {covering} {(covering == 1 ? "test" : "tests")}") : "";
            string detail = string.Create(s_invariant, $"line {mutant.Location.StartLine} · {mutant.MutatorId}{tests}{(mutant.Static ? " · static" : "")}");
            double x = Margin + PdfDocument.Measure(status, PdfFont.Bold, 9) + 8;
            Text(x, PdfText.Fit(detail, PdfFont.Regular, 9, Right - 50 - x), PdfFont.Regular, 9, s_text);
            RightText(Right, "#" + mutant.Id.ToString(s_invariant), PdfFont.Regular, s_muted);
            _y += 5;
            Code('-', removed, s_removed);
            Code('+', added, s_added);
        }

        private void Code(char sign, List<CodeRow> lines, PdfColor background)
        {
            _page.Fill(Margin, _y, Content, CodeLine * lines.Count, background);
            for (int i = 0; i < lines.Count; i++)
            {
                double baseline = _y + 8.5;
                if (lines[i].Starts)
                {
                    _page.Text(Margin + 5, baseline, sign.ToString(), PdfFont.Mono, CodeSize, s_muted);
                }

                _page.Text(Margin + 16, baseline, lines[i].Text, PdfFont.Mono, CodeSize, s_text);
                _y += CodeLine;
            }
        }

        /// <summary>A printed row of code: a line of it, or the rest of a line too long for one row.</summary>
        private readonly record struct CodeRow(string Text, bool Starts);

        /// <summary>Code as rows that fit the page, cut after <see cref="MaxCodeLines"/>.</summary>
        private static List<CodeRow> Wrap(string[] code)
        {
            int columns = (int)((Content - 21) / (0.6 * CodeSize));
            var lines = new List<CodeRow>();
            foreach (string line in code)
            {
                string text = PdfDocument.Printable(line);
                for (int start = 0; start == 0 || start < text.Length; start += columns)
                {
                    if (lines.Count == MaxCodeLines)
                    {
                        lines[^1] = new("... (cut; the HTML report shows all of it)", Starts: true);
                        return lines;
                    }

                    lines.Add(new(text.Substring(start, Math.Min(columns, text.Length - start)), Starts: start == 0));
                }
            }

            return lines;
        }

        private void Footers()
        {
            _y = PdfDocument.Height - 30;
            for (int i = 0; i < _document.Pages.Count; i++)
            {
                _page = _document.Pages[i];
                Text(Margin, PdfText.Fit(_document.Title, PdfFont.Regular, 8, Content - 60), PdfFont.Regular, 8, s_muted);
                RightText(Right, string.Create(s_invariant, $"{i + 1} / {_document.Pages.Count}"), PdfFont.Regular, s_muted, 8);
            }
        }

        private void Heading(string text, int level)
        {
            Ensure(110);
            _y += 30;
            _document.AddBookmark(text, _page, _y - 20, level);
            Text(Margin, text, PdfFont.Bold, 14, s_text);
            _y += 6;
        }

        /// <summary>Text broken at spaces to the page's width; a word too long for a line is broken anywhere.</summary>
        private void Paragraph(string text, PdfFont font, double size, PdfColor color)
        {
            foreach (string line in PdfText.Wrap(text, font, size, Content))
            {
                Ensure(size + 5);
                _y += size + 3.5;
                Text(Margin, line, font, size, color);
            }

            _y += 4;
        }

        /// <summary>
        /// Starts a new page when less than <paramref name="height"/> is left; true when it did. Nothing asked for is
        /// taller than a page (see <see cref="MaxCodeLines"/>).
        /// </summary>
        private bool Ensure(double height)
        {
            if (_y + height <= Bottom)
            {
                return false;
            }

            _page = _document.AddPage();
            _y = Margin;
            return true;
        }

        private void Text(double x, string text, PdfFont font, double size, PdfColor color) => _page.Text(x, _y, text, font, size, color);

        private void RightText(double right, string text, PdfFont font, PdfColor color, double size = 9) =>
            Text(right - PdfDocument.Measure(text, font, size), text, font, size, color);

        /// <summary>The outcomes as segments as wide as their share of the mutants.</summary>
        private void Bar(double x, double y, double width, double height, MutationScore score)
        {
            if (score.Total == 0)
            {
                _page.Fill(x, y, width, height, s_rule);
            }

            foreach ((string _, int count, string kind) in ReportFormats.Outcomes(score).Where(o => o.Count > 0))
            {
                double segment = width * count / score.Total;
                _page.Fill(x, y, segment, height, OutcomeColor(kind));
                x += segment;
            }
        }

        private PdfColor ScoreColor(double? score, bool breaks = true) =>
            breaks && _thresholds.Breaks(score) ? s_danger : _thresholds.Classify(score) switch
            {
                "good" => s_good,
                "warning" => s_warning,
                "danger" => s_danger,
                _ => s_muted,
            };

        private static PdfColor OutcomeColor(string kind) => kind switch
        {
            "killed" => s_good,
            "timeout" => new PdfColor(0xbf, 0x87, 0x00),
            "hitlimit" => new PdfColor(0x0e, 0x74, 0x90),
            "survived" => s_danger,
            "nocoverage" => s_uncovered,
            _ => new PdfColor(0xc8, 0xcc, 0xd1),
        };

        private static string Count(int value) => value.ToString(s_invariant);
    }
}

/// <summary>Fits text into a width.</summary>
internal static class PdfText
{
    /// <summary>The text as lines that fit the width, broken at spaces; a word too long for a line is broken anywhere.</summary>
    public static IEnumerable<string> Wrap(string text, PdfFont font, double size, double width)
    {
        foreach (string part in text.ReplaceLineEndings("\n").Split('\n'))
        {
            string rest = PdfDocument.Printable(part).Trim();
            while (rest.Length > 0)
            {
                int fits = Fitting(rest, font, size, width);
                int cut = fits == rest.Length ? fits : rest.LastIndexOf(' ', fits);
                cut = cut == -1 ? fits : cut;
                yield return rest[..cut].TrimEnd();
                rest = rest[cut..].TrimStart();
            }
        }
    }

    /// <summary>How many of the text's first characters fit the width; at least one.</summary>
    private static int Fitting(string text, PdfFont font, double size, double width)
    {
        double used = 0;
        for (int i = 0; i < text.Length; i++)
        {
            used += PdfDocument.Measure(text.Substring(i, 1), font, size);
            if (used > width)
            {
                return Math.Max(i, 1);
            }
        }

        return text.Length;
    }

    /// <summary>The text, its end cut to fit the width.</summary>
    public static string Fit(string text, PdfFont font, double size, double width)
    {
        text = PdfDocument.Printable(text);
        int fits = Fitting(text, font, size, width);
        return fits == text.Length ? text : text[..Fitting(text, font, size, width - size)] + "…";
    }

    /// <summary>The text, its start cut to fit the width: the end of a path says the most.</summary>
    public static string FitEnd(string text, PdfFont font, double size, double width)
    {
        text = PdfDocument.Printable(text);
        if (PdfDocument.Measure(text, font, size) <= width)
        {
            return text;
        }

        double room = width - PdfDocument.Measure("…", font, size);
        int start = 0;
        while (start < text.Length - 1 && PdfDocument.Measure(text[start..], font, size) > room)
        {
            start++;
        }

        return "…" + text[start..];
    }
}

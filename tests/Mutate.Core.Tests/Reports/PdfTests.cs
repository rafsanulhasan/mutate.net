using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace MutateNet.Core.Tests;

public sealed partial class PdfTests
{
    internal static string Pdf(MutationReport report, Func<ReportProject, string, string?>? readSource = null)
    {
        using var stream = new MemoryStream();
        PdfReport.Write(report, stream, readSource ?? ((_, _) => null));
        return Readable(stream.ToArray());
    }

    private static string Save(PdfDocument document)
    {
        using var stream = new MemoryStream();
        document.Save(stream);
        return Readable(stream.ToArray());
    }

    /// <summary>
    /// The file with its streams unpacked and its bytes above 0x7e as \xNN. How well the pages are packed differs by
    /// platform, so lengths and offsets are left out, but checked.
    /// </summary>
    private static string Readable(byte[] pdf)
    {
        string raw = Encoding.Latin1.GetString(pdf);
        var text = new StringBuilder();
        int at = 0;
        foreach (Match match in StreamStart().Matches(raw))
        {
            int start = match.Index + match.Length, length = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            using var zlib = new ZLibStream(new MemoryStream(pdf, start, length), CompressionMode.Decompress);
            using var reader = new StreamReader(zlib);
            text.Append(raw, at, match.Index - at).Append("<< /Length ... /Filter /FlateDecode >>\nstream\n").Append(reader.ReadToEnd());
            at = start + length;
        }

        int xref = raw.LastIndexOf("xref\n0 ", StringComparison.Ordinal);
        text.Append(raw, at, xref - at);
        MatchCollection entries = XrefEntry().Matches(raw[xref..]);
        for (int i = 0; i < entries.Count; i++)
        {
            Assert.StartsWith($"{i + 1} 0 obj\n", raw[int.Parse(entries[i].Groups[1].Value, CultureInfo.InvariantCulture)..], StringComparison.Ordinal);
        }

        string tail = XrefEntry().Replace(raw[xref..], "").Replace($"startxref\n{xref}\n", "startxref\n...\n", StringComparison.Ordinal);
        text.Append(CultureInfo.InvariantCulture, $"{entries.Count} offsets\n").Append(tail);
        return Unprintable().Replace(text.ToString(), m => $"\\x{(int)m.Value[0]:x2}");
    }

    [GeneratedRegex(@"<< /Length (\d+) /Filter /FlateDecode >>\nstream\n")]
    private static partial Regex StreamStart();

    [GeneratedRegex(@"(\d{10}) 00000 n \n")]
    private static partial Regex XrefEntry();

    [GeneratedRegex(@"[^\n -~]")]
    private static partial Regex Unprintable();

    [Fact]
    public void Pdf_of_a_run_with_every_outcome() => Approved.Matches("full.pdf.txt", Pdf(Sample.Full(), Sample.FullSource));

    [Fact]
    public void Pdf_of_a_run_without_mutants() => Approved.Matches("empty.pdf.txt", Pdf(Sample.Report()));

    [Fact]
    public void Pdf_of_a_run_over_several_pages()
    {
        // Enough files for their table to need a second page, then one with enough survivors to go on over pages.
        const string Path = "a/path/that/is/much/too/long/for/the/column/of/the/table/and/for/the/heading/above/its/mutants/too/so/that/its/start/is/cut/off/File.cs";
        List<Mutant> mutants = [.. Enumerable.Range(1, 45).Select(i => Sample.Mutant(i, i % 3 == 0 ? MutantStatus.NoCoverage : MutantStatus.Killed, file: $"src/F{i:00}.cs"))];
        mutants.AddRange(Enumerable.Range(46, 14).Select(i => Sample.Mutant(i, MutantStatus.Survived, i, file: "src/Z.cs", mutator: "a.very-long-mutator-id" + new string('x', i * 2))));
        mutants.AddRange(Enumerable.Range(60, 20).Select(i => Sample.Mutant(i, MutantStatus.Survived, i, file: "z/" + Path)));

        Approved.Matches("pages.pdf.txt", Pdf(Sample.Report([.. mutants])));
    }

    [Fact]
    public void Pages_break_where_the_next_part_does_not_fit()
    {
        // More and more lines above the tables move the end of the page through every part of the report.
        var breaks = new StringBuilder();
        for (int errors = 0; errors <= 40; errors++)
        {
            Mutant[] mutants = [.. Enumerable.Range(1, 6).Select(i => Sample.Mutant(i, MutantStatus.Survived, i, file: i < 5 ? "a.cs" : "b.cs"))];
            string pdf = Pdf(Sample.Report(
                null,
                Sample.Project("First", "/first", "go", mutants, [.. Enumerable.Range(1, errors).Select(i => $"error {i}")]),
                Sample.Project("Second", "/second", "go", [Sample.Mutant(7, MutantStatus.Killed)])));

            breaks.Append(CultureInfo.InvariantCulture, $"{errors} errors:");
            foreach (string[] page in pdf.Split("\nstream\n")[1..].Select(p => p.Split("\n\nendstream")[0].Split('\n')))
            {
                (double Y, string Text)[] lines = [.. page.Select(l => TextLine().Match(l)).Where(m => m.Success)
                    .Select(m => (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Groups[2].Value))];
                (double Y, string Text)[] body = lines[..^2]; // without the footer
                Assert.All(body, line => Assert.InRange(line.Y, 56, 794));
                breaks.Append(CultureInfo.InvariantCulture, $" | {body[0].Text} ... {body[^1].Text} at {body[^1].Y}");
            }

            breaks.Append('\n');
        }

        Approved.Matches("breaks.txt", breaks.ToString());
    }

    [GeneratedRegex(@"^BT .* Tf \S+ (\S+) Td \((.*)\) Tj ET$")]
    private static partial Regex TextLine();

    // The lines of the first error move the others: after nine the last one needs all that is left of the page, and
    // after three the next one would need a little more than is left.
    [Theory]
    [InlineData(9, 24)]
    [InlineData(3, 28)]
    public void A_line_is_on_the_page_when_it_just_fits(int linesOfTheFirst, int last)
    {
        string[] errors = [string.Join('\n', Enumerable.Range(1, linesOfTheFirst)), .. Enumerable.Range(1, last + 1).Select(i => $"error {i}")];

        string[] pages = Pdf(Sample.Report(null, Sample.Project("P", "/p", "go", [], errors))).Split("\nendstream");

        Assert.Contains($"Td (P failed: error {last}) Tj", pages[0], StringComparison.Ordinal);
        Assert.Contains($"Td (P failed: error {last + 1}) Tj", pages[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Pdf_colours_the_score_by_the_break_threshold_too_but_only_the_score()
    {
        MutationReport report = Sample.Report(
            new MutationThresholds(90, 30, 60),
            Sample.Project("Calc", "/repo/Calc.csproj", "csharp", [Sample.Mutant(1, MutantStatus.Killed), Sample.Mutant(2, MutantStatus.Survived)]));

        string[] colours = [.. Regex.Matches(Pdf(report), @"BT (\S+ \S+ \S+) rg /F1 (\d+) Tf .* \(50\.0%\)").Select(m => m.Groups[2].Value + ": " + m.Groups[1].Value)];

        // The score is red, the score of the covered code and the one of the file are yellow.
        Assert.Equal(["24: 0.812 0.133 0.18", "24: 0.604 0.404 0", "9: 0.604 0.404 0"], colours);
    }

    [Fact]
    public void Undetected_mutants_at_one_place_are_in_the_order_of_their_ids()
    {
        string pdf = Pdf(Sample.Report(Sample.Mutant(1, MutantStatus.Survived, 2), Sample.Mutant(3, MutantStatus.Survived), Sample.Mutant(2, MutantStatus.Survived)));

        Assert.Equal(["#2", "#3", "#1"], Regex.Matches(pdf, @"\((#\d)\)").Select(m => m.Groups[1].Value));
    }

    [Fact]
    public void Only_the_source_of_files_with_undetected_mutants_is_read()
    {
        var read = new List<string>();
        MutationReport report = Sample.Report(Sample.Mutant(1, MutantStatus.Killed, file: "a.cs"), Sample.Mutant(2, MutantStatus.Survived, file: "b.cs"));

        Pdf(report, (project, file) =>
        {
            read.Add(project.Name + "/" + file);
            return null;
        });

        Assert.Equal(["Calc/b.cs"], read);
    }

    // At size 1000 a character is as wide as its number in the metrics: a 556, b 556, l 222, W 944, a space 278.
    [Theory]
    [InlineData("ab", 1112, "ab")]
    [InlineData("ab", 1111, "a|b")]
    [InlineData("ab ab", 1112, "ab|ab")]
    [InlineData("ab  ab", 2000, "ab|ab")]
    [InlineData("  ab \r\n\nl\r\nb  ", 1112, "ab|l|b")]
    [InlineData("l abab", 1112, "l|ab|ab")]
    [InlineData("W", 1, "W")]
    [InlineData("Wa", 1, "W|a")]
    [InlineData("\t", 9000, "")]
    [InlineData("本", 9000, "\\u672c")]
    public void Text_wraps_at_spaces_or_else_anywhere(string text, double width, string lines) =>
        Assert.Equal(lines.Length == 0 ? [] : lines.Split('|'), PdfText.Wrap(text, PdfFont.Regular, 1000, width));

    // The ellipsis is 1000 wide.
    [Theory]
    [InlineData("abab", 2224, "abab", "abab")]
    [InlineData("ababl", 2224, "ab…", "…bl")]
    [InlineData("lllll", 1109, "l…", "…l")]
    [InlineData("lllllll", 1444, "ll…", "…ll")]
    [InlineData("lllllll", 1443, "l…", "…l")]
    [InlineData("llWWl", 1500, "ll…", "…l")]
    [InlineData("abc", 0, "a…", "…c")]
    [InlineData("本", 9000, "\\u672c", "\\u672c")]
    public void Text_is_cut_at_its_end_or_its_start_to_fit(string text, double width, string end, string start)
    {
        Assert.Equal(end, PdfText.Fit(text, PdfFont.Regular, 1000, width));
        Assert.Equal(start, PdfText.FitEnd(text, PdfFont.Regular, 1000, width));
    }

    [Fact]
    public void Pdf_breaks_long_text_and_code()
    {
        // 93 characters fit a row of code, and 12 rows are shown.
        string row = string.Concat(Enumerable.Repeat("0123456789", 10))[..93];
        MutationReport report = MutationReport.Create(
            "1.2.3",
            Sample.Start,
            Sample.Start.AddSeconds(1),
            [
                Sample.Project(
                    "A project with a name of " + new string('W', 80),
                    "/repo/a.csproj",
                    "csharp",
                    [
                        Sample.Mutant(1, MutantStatus.Survived, original: row, replacement: row + "!"),
                        Sample.Mutant(2, MutantStatus.Survived, 2, original: string.Join('\n', Enumerable.Repeat("x();", 12)), replacement: string.Join('\n', Enumerable.Repeat("y();", 13))),
                        Sample.Mutant(3, MutantStatus.Survived, 3, original: row + row + row[..5], replacement: ""),
                    ],
                    "One line.\r\nAnother line, of words that need more than the width of the page, so that it is broken where there is a space between two of them.\n\n"
                        + new string('m', 150)),
            ]);

        Approved.Matches("wrapped.pdf.txt", Pdf(report));
    }

    [Fact]
    public void Pdf_breaks_a_legend_of_large_numbers() =>
        Approved.Matches("legend.pdf.txt", Pdf(WithScore(new MutationScore(1_234_567_890, 123_456_789, 0, 0, 123_456_789, 0, 0, 0, 23_456_789, 0, MutationScore.StopsCount))));

    [Fact]
    public void Pdf_does_not_break_a_legend_that_just_fits()
    {
        string pdf = Pdf(WithScore(new MutationScore(1_234_567, 1_234_567, 0, 0, 1_234_567, 0, 0, 0, 12, 0, MutationScore.StopsLeftOut)));

        // The last entry ends less than the gap between two of them before the margin.
        Assert.Matches(@"Tf 60 617\.89 Td \(Killed 1234567 \\\(33\.3%\\\)\)", pdf);
        Assert.Matches(@"Tf 4\d\d\.\d+ 617\.89 Td \(Pending 12 \\\(0\.0%\\\)\)", pdf);
    }

    private static MutationReport WithScore(MutationScore score) => new()
    {
        ToolVersion = "1",
        StartedAt = Sample.Start,
        EndedAt = Sample.Start,
        Phases = [],
        Projects = Sample.Report().Projects,
        Score = score,
    };

    [Fact]
    public void A_document_without_bookmarks_has_no_outline()
    {
        var document = new PdfDocument { Title = "T é", Producer = "P", CreatedAt = Sample.Start };
        document.AddPage().Fill(1, 2.5, 3, 4, new PdfColor(0x33, 0x66, 0x99));
        document.AddPage().Text(10, 20.257, "(a) \\ é€ ~", PdfFont.Mono, 9.5, new PdfColor(0xff, 0x00, 0x80));

        Approved.Matches("plain.pdf.txt", Save(document));
    }

    [Fact]
    public void Bookmarks_form_a_tree_of_two_levels()
    {
        var document = new PdfDocument { Title = "T", Producer = "P", CreatedAt = Sample.Start };
        PdfPage first = document.AddPage(), second = document.AddPage();
        document.AddBookmark("A", first, 0, 0);
        document.AddBookmark("A1", first, 10, 1);
        document.AddBookmark("B", first, 20, 0);
        document.AddBookmark("C", second, 30.5, 0);
        document.AddBookmark("C1", second, 40, 1);
        document.AddBookmark("C2", second, 50, 1);
        document.AddBookmark("C3", second, 60, 1);

        Approved.Matches("bookmarks.pdf.txt", Save(document));
    }

    [Fact]
    public void Pages_are_in_the_order_they_were_added()
    {
        var document = new PdfDocument { Title = "T", Producer = "P", CreatedAt = Sample.Start };

        PdfPage first = document.AddPage(), second = document.AddPage();

        Assert.Equal([first, second], document.Pages);
    }

    [Fact]
    public void Text_without_characters_draws_nothing()
    {
        var page = new PdfPage();
        page.Text(1, 2, "", PdfFont.Bold, 9, default);

        Assert.Equal("", page.Content);
    }

    [Fact]
    public void Text_is_drawn_as_the_fonts_can_show_it()
    {
        var page = new PdfPage();
        page.Text(1, 2, "\tl本€", PdfFont.Regular, 9, default);

        Assert.Equal("BT 0 0 0 rg /F0 9 Tf 1 839.89 Td (    l\\\\u672c\\200) Tj ET\n", page.Content);
    }

    [Fact]
    public void Printable_text_is_not_copied()
    {
        string text = new(['a', ' ', '~']);

        Assert.Same(text, PdfDocument.Printable(text));
    }

    [Theory]
    [InlineData(" ~", " ~")]
    [InlineData("a\tb", "a    b")]
    [InlineData("\u007f", "\\u007f")]
    [InlineData("\0", "\\u0000")]
    [InlineData("\u0080", "\\u0080")]
    [InlineData("\u00a0é\u00ff€\u0178", "\u00a0é\u00ff€\u0178")]
    [InlineData("本", "\\u672c")]
    [InlineData("a😀", "a\\U0001f600")]
    public void Printable_keeps_what_the_fonts_have_and_escapes_the_rest(string text, string expected) =>
        Assert.Equal(expected, PdfDocument.Printable(text));

    [Theory]
    [InlineData(' ', 0x20)]
    [InlineData('~', 0x7e)]
    [InlineData('\u007f', 0)]
    [InlineData('\0', 0)]
    [InlineData('€', 0x80)]
    [InlineData('…', 0x85)]
    [InlineData('\u0178', 0x9f)]
    [InlineData('\u009f', 0)]
    [InlineData('\u00a0', 0xa0)]
    [InlineData('\u00ff', 0xff)]
    [InlineData('\u0100', 0)]
    public void Characters_have_their_Windows_1252_code(char c, int code) => Assert.Equal(code, PdfDocument.Code(c));

    // The widths are in Adobe's metrics of the fonts: 278 for a space, 667 (bold 722) for an A, 584 for a tilde.
    [Theory]
    [InlineData(0, " A~", 10, 15.29)]
    [InlineData(1, " A~", 10, 15.84)]
    [InlineData(2, " A~", 10, 18.0)]
    [InlineData(2, " A~", 8.5, 15.3)] // not a number a float can hold
    [InlineData(0, "é…ÿ", 7, (556 + 1000 + 500) * 7.0 / 1000)]
    [InlineData(1, "é…ÿ", 7, (556 + 1000 + 556) * 7.0 / 1000)]
    [InlineData(0, "", 7, 0)]
    public void Text_is_as_wide_as_its_glyphs(int font, string text, double size, double width) =>
        Assert.Equal(width, PdfDocument.Measure(text, (PdfFont)font, size), 1e-12);

    [Theory]
    [InlineData(0, "0")]
    [InlineData(1.5, "1.5")]
    [InlineData(0.126, "0.13")]
    [InlineData(1234567, "1234567")]
    [InlineData(-3, "-3")]
    public void Numbers_have_at_most_two_decimals(double value, string expected) => Assert.Equal(expected, PdfPage.N(value));

    [Theory]
    [InlineData(1, 1, 1, 4, true)]
    [InlineData(1, 3, 1, 4, true)] // the end of the first line
    [InlineData(1, 5, 1, 6, false)] // past it
    [InlineData(0, 1, 1, 4, false)]
    [InlineData(1, 0, 1, 4, false)]
    [InlineData(1, 1, 3, 1, false)]
    [InlineData(2, 1, 1, 1, false)]
    [InlineData(1, 1, 1, 0, false)]
    [InlineData(1, 1, 1, 5, false)]
    public void A_change_outside_the_source_is_shown_alone(int startLine, int startColumn, int endLine, int endColumn, bool inside)
    {
        string[] lines = ["abc", "de"];
        Mutant mutant = Sample.Mutant(
            1,
            MutantStatus.Survived,
            startLine,
            startColumn,
            inside ? lines[0][(startColumn - 1)..(endColumn - 1)] : "abc",
            "X",
            endLine: endLine,
            endColumn: endColumn);

        (string[] before, string[] after) = PdfReport.Change(mutant, lines);

        Assert.Equal(["abc"], before);
        Assert.Equal([inside ? "abc"[..(startColumn - 1)] + "X" : "X"], after);
    }

    [Fact]
    public void A_change_shows_the_rest_of_its_first_and_last_line()
    {
        Mutant mutant = Sample.Mutant(1, MutantStatus.Survived, 1, 4, "b\nc", "B", endLine: 2, endColumn: 2);

        (string[] before, string[] after) = PdfReport.Change(mutant, ["  ab", "c  d ", "e"]);

        Assert.Equal(["  ab", "c  d"], before);
        Assert.Equal(["  aB  d"], after);
    }

    // A newline ends its line, so a change of one starts or ends past the last character or at the first.
    [Theory]
    [InlineData("\nde", 1, 4, 2, 3, "abc|de", "abcX")]
    [InlineData("abc\n", 1, 1, 2, 1, "abc|de", "Xde")]
    [InlineData("ab", 1, 1, 1, 3, "abc", "Xc")]
    [InlineData("xyz", 1, 1, 1, 4, "xyz", "X")] // the file has changed since
    public void A_change_shows_whole_lines_of_the_source_it_is_in(string original, int startLine, int startColumn, int endLine, int endColumn, string before, string after)
    {
        Mutant mutant = Sample.Mutant(1, MutantStatus.Survived, startLine, startColumn, original, "X", endLine: endLine, endColumn: endColumn);

        (string[] old, string[] changed) = PdfReport.Change(mutant, ["abc", "de"]);

        Assert.Equal(before.Split('|'), old);
        Assert.Equal([after], changed);
    }

    [Fact]
    public void Blank_lines_do_not_count_for_the_indentation()
    {
        Mutant mutant = Sample.Mutant(1, MutantStatus.Survived, original: "\t  a\n\n \n\t\tb  ", replacement: " c\n   \n");

        (string[] before, string[] after) = PdfReport.Change(mutant, null);

        Assert.Equal([" a", "", "", "b"], before);
        Assert.Equal(["c", "", ""], after);
    }

    [Fact]
    public void Missing_arguments_are_named()
    {
        MutationReport report = Sample.Report();

        Assert.Throws<ArgumentNullException>("report", () => PdfReport.Write(null!, Stream.Null, (_, _) => null));
        Assert.Throws<ArgumentNullException>("report", () => PdfReport.Write(null!, null!, null!));
        Assert.Throws<ArgumentNullException>("stream", () => PdfReport.Write(report, null!, null!));
        Assert.Throws<ArgumentNullException>("readSource", () => PdfReport.Write(report, Stream.Null, null!));
        Assert.Throws<ArgumentNullException>("stream", () => new PdfDocument { Title = "", Producer = "", CreatedAt = default }.Save(null!));
        Assert.Throws<ArgumentNullException>("text", () => PdfDocument.Printable(null!));
        Assert.Throws<ArgumentNullException>("text", () => PdfDocument.Measure(null!, PdfFont.Regular, 1));
    }
}

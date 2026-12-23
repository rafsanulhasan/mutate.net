using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace MutateNet.Core.Tests;

public sealed partial class PdfTests
{
    private static string Pdf(MutationReport report, Func<ReportProject, string, string?>? readSource = null)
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
    public void Pdf_breaks_a_legend_of_large_numbers()
    {
        MutationReport empty = Sample.Report();
        var report = new MutationReport
        {
            ToolVersion = "1",
            StartedAt = Sample.Start,
            EndedAt = Sample.Start,
            Phases = [],
            Projects = empty.Projects,
            Score = new MutationScore(1_234_567_890, 123_456_789, 0, 0, 123_456_789, 0, 0, 0, 23_456_789),
        };

        Approved.Matches("legend.pdf.txt", Pdf(report));
    }

    [Fact]
    public void A_document_without_bookmarks_has_no_outline()
    {
        var document = new PdfDocument { Title = "T é", Producer = "P", CreatedAt = Sample.Start };
        document.AddPage().Fill(1, 2.5, 3, 4, PdfColor.Hex(0x336699));
        document.AddPage().Text(10, 20.257, "(a) \\ é€ ~", PdfFont.Mono, 9.5, PdfColor.Hex(0xff0080));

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
        Assert.Throws<ArgumentNullException>("stream", () => PdfReport.Write(report, null!, (_, _) => null));
        Assert.Throws<ArgumentNullException>("readSource", () => PdfReport.Write(report, Stream.Null, null!));
        Assert.Throws<ArgumentNullException>("stream", () => new PdfDocument { Title = "", Producer = "", CreatedAt = default }.Save(null!));
        Assert.Throws<ArgumentNullException>("text", () => PdfDocument.Printable(null!));
        Assert.Throws<ArgumentNullException>("text", () => PdfDocument.Measure(null!, PdfFont.Regular, 1));
    }
}

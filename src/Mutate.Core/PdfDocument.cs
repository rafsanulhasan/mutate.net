using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace MutateNet.Core;

/// <summary>A font every PDF reader has built in, so no font file is embedded.</summary>
internal enum PdfFont
{
    Regular,
    Bold,
    Mono,
}

/// <summary>An RGB colour.</summary>
internal readonly record struct PdfColor(byte R, byte G, byte B)
{
    /// <summary>The colour of a hex value such as <c>0x1a7f37</c>.</summary>
    public static PdfColor Hex(int rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}

/// <summary>
/// A small PDF 1.7 writer: pages of text, rectangles and lines, with bookmarks. It covers what the PDF report needs
/// without a package. Text uses the standard Helvetica and Courier fonts with the Windows-1252 characters; any other
/// character is written as its escape (see <see cref="Printable"/>).
/// </summary>
internal sealed class PdfDocument
{
    /// <summary>The page width in points (A4).</summary>
    public const double Width = 595.28;

    /// <summary>The page height in points (A4).</summary>
    public const double Height = 841.89;

    private static readonly string[] s_fontNames = ["Helvetica", "Helvetica-Bold", "Courier"];

    private readonly List<PdfPage> _pages = [];
    private readonly List<Bookmark> _bookmarks = [];

    /// <summary>The title in the document's properties.</summary>
    public required string Title { get; init; }

    /// <summary>The program that made the document.</summary>
    public required string Producer { get; init; }

    /// <summary>When the document was made.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>The pages so far.</summary>
    public IReadOnlyList<PdfPage> Pages => _pages;

    private sealed record Bookmark(string Title, PdfPage Page, double Y, int Level);

    /// <summary>Adds an empty page.</summary>
    public PdfPage AddPage()
    {
        var page = new PdfPage();
        _pages.Add(page);
        return page;
    }

    /// <summary>
    /// Adds a bookmark to a place on a page, <paramref name="y"/> points from its top. A bookmark at level 1 sits
    /// under the last one at level 0.
    /// </summary>
    public void AddBookmark(string title, PdfPage page, double y, int level) => _bookmarks.Add(new(title, page, y, level));

    /// <summary>Writes the document.</summary>
    public void Save(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        // Object numbers: 1 catalog, 2 page tree, 3 info, the fonts, two per page (page, content), the bookmarks.
        const int FirstFont = 4;
        int firstPage = FirstFont + s_fontNames.Length;
        int outlines = firstPage + 2 * _pages.Count;
        var offsets = new List<long>();
        long position = 0;

        void Raw(ReadOnlySpan<byte> bytes)
        {
            stream.Write(bytes);
            position += bytes.Length;
        }

        void Object(string body, byte[]? content = null)
        {
            offsets.Add(position);
            Raw(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{offsets.Count} 0 obj\n{body}\n")));
            if (content is not null)
            {
                Raw("stream\n"u8);
                Raw(content);
                Raw("\nendstream\n"u8);
            }

            Raw("endobj\n"u8);
        }

        int PageObject(PdfPage page) => firstPage + 2 * _pages.IndexOf(page);

        // The second line marks the file as binary for tools that guess.
        Raw("%PDF-1.7\n%\u00e2\u00e3\u00cf\u00d3\n"u8);
        string bookmarksEntry = _bookmarks.Count > 0 ? $" /Outlines {outlines} 0 R /PageMode /UseOutlines" : "";
        Object($"<< /Type /Catalog /Pages 2 0 R /Lang (en) /ViewerPreferences << /DisplayDocTitle true >>{bookmarksEntry} >>");
        Object($"<< /Type /Pages /Count {_pages.Count} /Kids [{string.Join(' ', _pages.Select((_, i) => $"{firstPage + 2 * i} 0 R"))}] >>");
        Object($"<< /Title {TextString(Title)} /Producer {TextString(Producer)} /CreationDate (D:{CreatedAt.ToUniversalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}Z) >>");
        foreach (string font in s_fontNames)
        {
            Object($"<< /Type /Font /Subtype /Type1 /BaseFont /{font} /Encoding /WinAnsiEncoding >>");
        }

        string fonts = string.Join(' ', s_fontNames.Select((_, i) => $"/F{i} {FirstFont + i} 0 R"));
        for (int i = 0; i < _pages.Count; i++)
        {
            Object($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PdfPage.N(Width)} {PdfPage.N(Height)}] /Resources << /Font << {fonts} >> >> /Contents {firstPage + 2 * i + 1} 0 R >>");
            byte[] content = Compress(_pages[i].Content);
            Object($"<< /Length {content.Length} /Filter /FlateDecode >>", content);
        }

        if (_bookmarks.Count > 0)
        {
            WriteBookmarks(Object, PageObject, outlines);
        }

        long xref = position;
        var tail = new StringBuilder();
        tail.Append(CultureInfo.InvariantCulture, $"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (long offset in offsets)
        {
            tail.Append(CultureInfo.InvariantCulture, $"{offset:0000000000} 00000 n \n");
        }

        tail.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Info 3 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        Raw(Encoding.ASCII.GetBytes(tail.ToString()));
    }

    private void WriteBookmarks(Action<string, byte[]?> write, Func<PdfPage, int> pageObject, int root)
    {
        int Number(int index) => root + 1 + index;
        List<int> top = [.. Enumerable.Range(0, _bookmarks.Count).Where(i => _bookmarks[i].Level == 0)];
        write($"<< /Type /Outlines /First {Number(top[0])} 0 R /Last {Number(top[^1])} 0 R /Count {top.Count} >>", null);
        for (int i = 0; i < _bookmarks.Count; i++)
        {
            Bookmark bookmark = _bookmarks[i];
            int owner = top.FindLast(t => t <= i);
            int next = top.Find(t => t > i) is var after and > 0 ? after : _bookmarks.Count;
            var entry = new StringBuilder();
            entry.Append(CultureInfo.InvariantCulture, $"<< /Title {TextString(bookmark.Title)} /Dest [{pageObject(bookmark.Page)} 0 R /XYZ 0 {PdfPage.N(Height - bookmark.Y)} null]");
            if (bookmark.Level == 0)
            {
                int position = top.IndexOf(i);
                entry.Append(CultureInfo.InvariantCulture, $" /Parent {root} 0 R");
                Siblings(entry, position > 0 ? top[position - 1] : -1, position + 1 < top.Count ? top[position + 1] : -1);
                if (next > i + 1)
                {
                    // A negative count: the children are folded until the reader opens them.
                    entry.Append(CultureInfo.InvariantCulture, $" /First {Number(i + 1)} 0 R /Last {Number(next - 1)} 0 R /Count {-(next - i - 1)}");
                }
            }
            else
            {
                entry.Append(CultureInfo.InvariantCulture, $" /Parent {Number(owner)} 0 R");
                Siblings(entry, i - 1 > owner ? i - 1 : -1, i + 1 < next ? i + 1 : -1);
            }

            write(entry.Append(" >>").ToString(), null);
        }

        void Siblings(StringBuilder entry, int previous, int following)
        {
            if (previous >= 0)
            {
                entry.Append(CultureInfo.InvariantCulture, $" /Prev {Number(previous)} 0 R");
            }

            if (following >= 0)
            {
                entry.Append(CultureInfo.InvariantCulture, $" /Next {Number(following)} 0 R");
            }
        }
    }

    private static byte[] Compress(string content)
    {
        using var buffer = new MemoryStream();
        using (var zlib = new ZLibStream(buffer, CompressionLevel.Optimal))
        {
            zlib.Write(Encoding.ASCII.GetBytes(content));
        }

        return buffer.ToArray();
    }

    /// <summary>Text outside a page (a title), which may hold any character: UTF-16 with a byte-order mark, in hex.</summary>
    private static string TextString(string text) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text)) + ">";

    /// <summary>
    /// The text as the built-in fonts can show it: a tab becomes four spaces, and a character outside Windows-1252
    /// its escape, <c>\uXXXX</c> (<c>\UXXXXXXXX</c> above U+FFFF), so nothing is lost without a trace.
    /// </summary>
    public static string Printable(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.All(c => c is >= ' ' and <= '~'))
        {
            return text;
        }

        var result = new StringBuilder(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
        {
            _ = rune.Value == '\t' ? result.Append("    ")
                : rune.IsBmp && Code((char)rune.Value) > 0 ? result.Append((char)rune.Value)
                : rune.IsBmp ? result.Append(CultureInfo.InvariantCulture, $"\\u{rune.Value:x4}")
                : result.Append(CultureInfo.InvariantCulture, $"\\U{rune.Value:x8}");
        }

        return result.ToString();
    }

    /// <summary>The width of <see cref="Printable"/> text in points.</summary>
    public static double Measure(string text, PdfFont font, double size)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (font == PdfFont.Mono)
        {
            return text.Length * 0.6 * size;
        }

        ReadOnlySpan<short> widths = font == PdfFont.Bold ? BoldWidths : RegularWidths;
        int total = 0;
        foreach (char c in text)
        {
            total += widths[Math.Max(Code(c), 32) - 32];
        }

        return total * size / 1000;
    }

    /// <summary>The character's Windows-1252 code; 0 when it has none.</summary>
    internal static int Code(char c) =>
        c is (>= ' ' and <= '~') or (>= '\u00a0' and <= '\u00ff') ? c : c != '\0' && High.IndexOf(c) is var index and >= 0 ? 0x80 + index : 0;

    // Codes 0x80 to 0x9f; U+0000 marks the five that are not assigned.
    private const string High =
        "\u20ac\0\u201a\u0192\u201e\u2026\u2020\u2021\u02c6\u2030\u0160\u2039\u0152\0\u017d\0\0\u2018\u2019\u201c\u201d\u2022\u2013\u2014\u02dc\u2122\u0161\u203a\u0153\0\u017e\u0178";

    // Glyph widths for codes 32 to 255, in thousandths of the font size, from Adobe's metrics for the standard fonts.
    private static ReadOnlySpan<short> RegularWidths =>
    [
        278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
        1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
        333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556,
        556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584, 350,
        556, 350, 222, 556, 333, 1000, 556, 556, 333, 1000, 667, 333, 1000, 350, 611, 350,
        350, 222, 222, 333, 333, 350, 556, 1000, 333, 1000, 500, 333, 944, 350, 500, 667,
        278, 333, 556, 556, 556, 556, 260, 556, 333, 737, 370, 556, 584, 333, 737, 333,
        400, 584, 333, 333, 333, 556, 537, 278, 333, 333, 365, 556, 834, 834, 834, 611,
        667, 667, 667, 667, 667, 667, 1000, 722, 667, 667, 667, 667, 278, 278, 278, 278,
        722, 722, 778, 778, 778, 778, 778, 584, 778, 722, 722, 722, 722, 667, 667, 611,
        556, 556, 556, 556, 556, 556, 889, 500, 556, 556, 556, 556, 278, 278, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 584, 611, 556, 556, 556, 556, 500, 556, 500,
    ];

    private static ReadOnlySpan<short> BoldWidths =>
    [
        278, 333, 474, 556, 556, 889, 722, 238, 333, 333, 389, 584, 278, 333, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 333, 333, 584, 584, 584, 611,
        975, 722, 722, 722, 722, 667, 611, 778, 722, 278, 556, 722, 611, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 333, 278, 333, 584, 556,
        333, 556, 611, 556, 611, 556, 333, 611, 611, 278, 278, 556, 278, 889, 611, 611,
        611, 611, 389, 556, 333, 611, 556, 778, 556, 556, 500, 389, 280, 389, 584, 350,
        556, 350, 278, 556, 500, 1000, 556, 556, 333, 1000, 667, 333, 1000, 350, 611, 350,
        350, 278, 278, 500, 500, 350, 556, 1000, 333, 1000, 556, 333, 944, 350, 500, 667,
        278, 333, 556, 556, 556, 556, 280, 556, 333, 737, 370, 556, 584, 333, 737, 333,
        400, 584, 333, 333, 333, 611, 556, 278, 333, 333, 365, 556, 834, 834, 834, 611,
        722, 722, 722, 722, 722, 722, 1000, 722, 667, 667, 667, 667, 278, 278, 278, 278,
        722, 722, 778, 778, 778, 778, 778, 584, 778, 722, 722, 722, 722, 667, 667, 611,
        556, 556, 556, 556, 556, 556, 889, 556, 556, 556, 556, 556, 278, 278, 278, 278,
        611, 611, 611, 611, 611, 611, 611, 584, 611, 611, 611, 611, 611, 556, 611, 556,
    ];
}

/// <summary>A page under construction. Positions are in points from the top left corner.</summary>
internal sealed class PdfPage
{
    private readonly StringBuilder _content = new();

    /// <summary>The page's drawing commands.</summary>
    public string Content => _content.ToString();

    /// <summary>Fills a rectangle.</summary>
    public void Fill(double x, double y, double width, double height, PdfColor color) =>
        _content.Append(CultureInfo.InvariantCulture, $"{Color(color)} rg {N(x)} {N(PdfDocument.Height - y - height)} {N(width)} {N(height)} re f\n");

    /// <summary>Writes one line of text with its baseline at <paramref name="y"/>.</summary>
    public void Text(double x, double y, string text, PdfFont font, double size, PdfColor color)
    {
        text = PdfDocument.Printable(text);
        if (text.Length == 0)
        {
            return;
        }

        _content.Append(CultureInfo.InvariantCulture, $"BT {Color(color)} rg /F{(int)font} {N(size)} Tf {N(x)} {N(PdfDocument.Height - y)} Td (");
        foreach (char c in text)
        {
            int code = PdfDocument.Code(c);
            _ = c is '(' or ')' or '\\' ? _content.Append('\\').Append(c)
                : code < 0x7f ? _content.Append(c)
                : _content.Append('\\').Append(Convert.ToString(code, 8));
        }

        _content.Append(") Tj ET\n");
    }

    /// <summary>A number as PDF writes it: no exponent, at most two decimals.</summary>
    public static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Color(PdfColor color) =>
        string.Create(CultureInfo.InvariantCulture, $"{color.R / 255.0:0.###} {color.G / 255.0:0.###} {color.B / 255.0:0.###}");
}

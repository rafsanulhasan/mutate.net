using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace MutateNet.Core.Tests;

public sealed partial class ToonAndPdfReportTests
{
    private const string Source = "class C\n{\n    bool F(int a, int b) => a < b;\n    string G() => \"é (日本)\";\n}\n";

    private static Mutant M(int id, int line, int start, int end, MutantStatus status, string original, string replacement, string file = "src/Calc.cs") => new()
    {
        Id = id,
        Key = new MutantKey((ulong)id),
        MutatorId = "rel.lt-to-le",
        Description = "a change",
        FilePath = file,
        Location = new SourceLocation(line, start, line, end, 0, end - start),
        OriginalText = original,
        ReplacementText = replacement,
        Status = status,
    };

    private static Mutant Survivor() => M(1, 3, 29, 34, MutantStatus.Survived, "a < b", "a <= b");

    private static MutationReport Report(params Mutant[] mutants) =>
        MutationReport.Create("1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddSeconds(3), [new MutationBuildResult
        {
            ProjectName = "Calc",
            ProjectPath = "/repo/Calc.csproj",
            Language = "csharp",
            Mutants = mutants,
            Timings = new PhaseTimings(),
        }]);

    [Fact]
    public void Toon_writes_each_file_as_a_table_of_mutants()
    {
        Mutant killed = M(2, 4, 19, 28, MutantStatus.Killed, "\"x, y\"", "\"\"");
        killed.KillingTest = "Tests.G_works(value: 1)";

        string toon = ToonReport.Create(Report(killed, Survivor()));

        Assert.Equal("""
            tool: mutate.net
            version: 1.0.0
            startedAt: "1970-01-01T00:00:00Z"
            seconds: 3
            scoringRule: 2
            score: 50
            coveredScore: 50
            level: danger
            passed: true
            thresholds:
              high: 80
              low: 60
              break: 0
            mutants:
              total: 2
              killed: 1
              timeout: 0
              hitLimit: 0
              survived: 1
              noCoverage: 0
              pending: 0
            notCounted:
              unconfirmed: 0
              compileError: 0
              runtimeError: 0
              ignored: 0
            equivalentFiltered: 0
            projects[1]:
              - name: Calc
                path: /repo/Calc.csproj
                language: csharp
                score: 50
                files[1]:
                  - path: src/Calc.cs
                    score: 50
                    mutants[2]{id,line,column,status,mutator,original,replacement,killedBy}:
                      1,3,29,Survived,rel.lt-to-le,a < b,a <= b,null
                      2,4,19,Killed,rel.lt-to-le,"\"x, y\"","\"\"","Tests.G_works(value: 1)"
            """.ReplaceLineEndings("\n"), toon);
    }

    [Fact]
    public void Toon_replaces_an_unpaired_surrogate() =>
        Assert.Contains("a\ufffdb", ToonReport.Create(Report(M(1, 1, 1, 2, MutantStatus.Survived, "a\ud800b", "x"))), StringComparison.Ordinal);

    [Fact]
    public void Pdf_shows_the_score_and_the_whole_line_of_each_undetected_mutant()
    {
        string text = Text(Pdf(Report(Survivor(), M(2, 3, 5, 9, MutantStatus.Killed, "bool", "int")), Source));

        Assert.Contains("(50.0%)", text, StringComparison.Ordinal);
        Assert.Contains("(Undetected mutants \\(1\\))", text, StringComparison.Ordinal);
        Assert.Contains("(bool F\\(int a, int b\\) => a < b;)", text, StringComparison.Ordinal);
        Assert.Contains("(bool F\\(int a, int b\\) => a <= b;)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("(#2)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Pdf_escapes_characters_the_fonts_do_not_have()
    {
        string text = Text(Pdf(Report(M(1, 4, 19, 27, MutantStatus.NoCoverage, "\"é (日本)\"", "\"\"")), Source));

        Assert.Contains("(string G\\(\\) => \"\\351 \\(\\\\u65e5\\\\u672c\\)\";)", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("a different file")]
    public void Pdf_shows_only_the_change_when_the_source_does_not_match(string? source)
    {
        (string[] before, string[] after) = PdfReport.Change(Survivor(), source?.Split('\n'));

        Assert.Equal(["a < b"], before);
        Assert.Equal(["a <= b"], after);
    }

    [Fact]
    public void Pdf_removes_the_indentation_of_the_original_from_both_sides()
    {
        Mutant mutant = new()
        {
            Id = 1,
            Key = new MutantKey(1),
            MutatorId = "block.remove",
            Description = "a change",
            FilePath = "a.cs",
            Location = new SourceLocation(2, 5, 4, 6, 0, 0),
            OriginalText = "{\r\n        Run();\r\n    }",
            ReplacementText = "{\n}",
        };

        (string[] before, string[] after) = PdfReport.Change(mutant, ["    if (x)", "    {", "        Run();", "    }"]);

        Assert.Equal(["{", "    Run();", "}"], before);
        Assert.Equal(["{", "}"], after);
    }

    [Fact]
    public void Pdf_object_offsets_are_right_over_many_pages()
    {
        byte[] pdf = Pdf(Report([.. Enumerable.Range(1, 300).Select(i => M(i, i, 1, 6, MutantStatus.Survived, "a < b", "a <= b", $"src/File{i % 7}.cs"))]), null);
        string raw = Encoding.Latin1.GetString(pdf);

        int xref = int.Parse(StartXref().Match(raw).Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.StartsWith("xref\n", raw[xref..], StringComparison.Ordinal);
        MatchCollection entries = XrefEntry().Matches(raw[xref..]);
        for (int i = 0; i < entries.Count; i++)
        {
            int offset = int.Parse(entries[i].Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.StartsWith($"{i + 1} 0 obj\n", raw[offset..], StringComparison.Ordinal);
        }

        Assert.Contains($"/Size {entries.Count + 1} ", raw, StringComparison.Ordinal);
        Assert.True(Regex.Count(raw, "/Type /Page /Parent") > 10);
        Assert.Equal(300, Regex.Count(Text(pdf), @"\(#\d+\)"));
    }

    [Fact]
    public void Pdf_of_an_empty_report_is_one_page()
    {
        byte[] pdf = Pdf(Report(), null);

        Assert.Contains("/Count 1 ", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
        Assert.Contains("(n/a)", Text(pdf), StringComparison.Ordinal);
    }

    private static byte[] Pdf(MutationReport report, string? source)
    {
        using var stream = new MemoryStream();
        PdfReport.Write(report, stream, (_, _) => source);
        return stream.ToArray();
    }

    /// <summary>The drawing commands of every page.</summary>
    private static string Text(byte[] pdf)
    {
        string raw = Encoding.Latin1.GetString(pdf);
        var text = new StringBuilder();
        foreach (Match match in StreamStart().Matches(raw))
        {
            int length = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            using var zlib = new ZLibStream(new MemoryStream(pdf, match.Index + match.Length, length), CompressionMode.Decompress);
            using var reader = new StreamReader(zlib);
            text.Append(reader.ReadToEnd());
        }

        return text.ToString();
    }

    [GeneratedRegex(@"/Length (\d+) /Filter /FlateDecode >>\nstream\n")]
    private static partial Regex StreamStart();

    [GeneratedRegex(@"startxref\n(\d+)\n%%EOF\n$")]
    private static partial Regex StartXref();

    [GeneratedRegex(@"(\d{10}) 00000 n ")]
    private static partial Regex XrefEntry();
}

using System.Buffers;
using System.Text;
using System.Text.Json;

namespace MutateNet.Core.Tests;

public sealed class ReportUploadDocumentTests
{
    private const string Head = "\"toolVersion\":\"1\",\"startedAt\":\"2026-01-01T00:00:00+00:00\",\"endedAt\":\"2026-01-01T00:00:01+00:00\"";
    private const string Score = "\"score\":{\"killed\":0,\"survived\":0,\"timeout\":0,\"hitLimit\":0,\"noCoverage\":0,\"compileError\":0,\"runtimeError\":0,\"ignored\":0,\"pending\":0}";

    private static Dictionary<string, Dictionary<string, string>> Sources(string sources) =>
        ReportUploadDocument.Read(Encoding.UTF8.GetBytes($"{{{Head},\"phases\":[],\"projects\":[],{Score}{sources}}}")).Sources;

    [Fact]
    public async Task The_document_is_the_report_with_the_sources_at_its_end()
    {
        MutationReport report = Sample.Full();
        var sources = new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["/repo/a"] = new Dictionary<string, string> { ["x.cs"] = "class X;\n", ["y.cs"] = "" },
            ["/repo/b"] = new Dictionary<string, string>(),
        };
        using var stream = new MemoryStream();
        await report.WriteAsync(stream, TestContext.Current.CancellationToken);
        using JsonDocument plain = JsonDocument.Parse(stream.ToArray());
        string json = JsonSerializer.Serialize(plain.RootElement);

        byte[] document = ReportUploadDocument.ToUtf8Bytes(report, sources);

        Assert.Equal(json[..^1] + ",\"sources\":{\"/repo/a\":{\"x.cs\":\"class X;\\n\",\"y.cs\":\"\"},\"/repo/b\":{}}}", Encoding.UTF8.GetString(document));
        (MutationReport read, Dictionary<string, Dictionary<string, string>> readSources) = ReportUploadDocument.Read(document);
        Assert.Equal(report.Score, read.Score);
        Assert.Equal(["/repo/a", "/repo/b"], readSources.Keys);
        Assert.Equal(new Dictionary<string, string> { ["x.cs"] = "class X;\n", ["y.cs"] = "" }, readSources["/repo/a"]);
        Assert.Empty(readSources["/repo/b"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Without_sources_it_is_the_plain_report(bool empty)
    {
        byte[] document = ReportUploadDocument.ToUtf8Bytes(Sample.Report(), empty ? new Dictionary<string, IReadOnlyDictionary<string, string>>() : null);

        using JsonDocument json = JsonDocument.Parse(document);
        Assert.False(json.RootElement.TryGetProperty(ReportUploadDocument.SourcesProperty, out _));
        Assert.Empty(ReportUploadDocument.Read(document).Sources);
    }

    [Theory]
    [InlineData("[]", "A report must be a JSON object.")]
    [InlineData("null", "A report must be a JSON object.")]
    [InlineData("{" + Head + ",\"phases\":[],\"projects\":null," + Score + "}", "A report needs 'projects' and 'phases'.")]
    [InlineData("{" + Head + ",\"phases\":null,\"projects\":[]," + Score + "}", "A report needs 'projects' and 'phases'.")]
    public void Something_else_is_refused(string json, string message) =>
        Assert.Equal(message, Assert.Throws<JsonException>(() => ReportUploadDocument.Read(Encoding.UTF8.GetBytes(json))).Message);

    [Fact]
    public void Sources_of_another_form_are_left_out()
    {
        Assert.Empty(Sources(""));
        Assert.Empty(Sources(",\"sources\":[1]"));

        Dictionary<string, Dictionary<string, string>> sources = Sources(",\"sources\":{\"a\":1,\"b\":{\"x\":1,\"y\":\"text\"}}");

        Assert.Equal(["b"], sources.Keys);
        Assert.Equal(new Dictionary<string, string> { ["y"] = "text" }, sources["b"]);
    }

    [Fact]
    public void The_last_of_two_equal_names_counts_as_in_other_JSON_readers()
    {
        Dictionary<string, Dictionary<string, string>> sources = Sources(",\"sources\":{\"a\":{\"x\":\"0\"},\"a\":{\"x\":\"1\",\"x\":\"2\"}}");

        Assert.Equal("2", sources["a"]["x"]);
    }

    [Fact]
    public void Missing_arguments_are_named()
    {
        Assert.Throws<ArgumentNullException>("output", () => ReportUploadDocument.Write(null!, Sample.Report(), null));
        Assert.Throws<ArgumentNullException>("report", () => ReportUploadDocument.Write(new ArrayBufferWriter<byte>(), null!, null));
    }
}

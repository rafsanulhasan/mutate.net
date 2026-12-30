using System.Text;
using System.Text.Json.Nodes;
using MutateNet.Core;
using NSubstitute;
using Shouldly;

namespace MutateNet.Dashboard.Tests;

/// <summary>Which reports of a folder are stored, and with what.</summary>
public sealed class ReportImporterTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 25, 0, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("mutate-import-").FullName;
    private readonly IReportStore _store = Substitute.For<IReportStore>();
    private readonly TimeProvider _time = Substitute.For<TimeProvider>();
    private readonly List<ReportUpload> _saved = [];

    public ReportImporterTests()
    {
        _time.GetUtcNow().Returns(s_now);
        _store.GetHistoryAsync(default!, default!, default, default, default).ReturnsForAnyArgs([]);
        _store.SaveAsync(Arg.Do<ReportUpload>(_saved.Add), Arg.Any<CancellationToken>()).Returns(1);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string path, string text)
    {
        string file = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private static string Report(DateTimeOffset ended, params string[] files)
    {
        JsonNode json = JsonNode.Parse(ReportUploadDocument.ToUtf8Bytes(TestDashboard.Report(1, 0, "Calc.csproj"), null))!;
        json["endedAt"] = ended;
        JsonArray all = json["projects"]![0]!["files"]!.AsArray();
        JsonNode one = all[0]!.DeepClone();
        all.Clear();
        foreach (string file in files)
        {
            JsonNode copy = one.DeepClone();
            copy["path"] = file;
            all.Add(copy);
        }

        return json.ToJsonString();
    }

    private Task<(int Found, string? Problem)> ImportAllAsync() =>
        new ReportImporter(_store, new DashboardOptions(), _time).ImportAllAsync("app", "main", _root, _root, Token);

    private Task<bool> ImportAsync(string file, long limit = 1_000_000) =>
        new ReportImporter(_store, new DashboardOptions { MaxReportBytes = limit }, _time).ImportAsync("app", "main", "", _root, file, Token);

    [Fact]
    public async Task Reports_are_looked_for_eight_folders_deep_but_not_among_what_tools_make()
    {
        string deep = string.Join('/', Enumerable.Range(1, 8));
        foreach (string folder in new[] { ".git", "node_modules", "bin", "OBJ", ".venv", "venv", "__pycache__", "target", ".mutate/work", $"{deep}/9", deep, "a/.mutate", "b" })
        {
            Write($"{folder}/{ReportImporter.FileName}", Report(s_now));
        }

        Directory.CreateDirectory(Path.Combine(_root, "c", ReportImporter.FileName));

        (int found, string? problem) = await ImportAllAsync();

        Assert.Multiple(
            () => (found, problem).ShouldBe((3, null)),
            () => _saved.Select(u => u.Module).ShouldBe(["b", "a", deep]));
    }

    [Fact]
    public async Task What_is_wrong_is_said_a_line_for_each_in_the_order_of_the_names()
    {
        string late = Report(s_now.AddDays(1).AddTicks(1));
        foreach (string folder in new[] { "c", "a", "d", "b" })
        {
            Write($"{folder}/{ReportImporter.FileName}", late);
        }

        (int found, string? problem) = await ImportAllAsync();

        Assert.Multiple(
            () => found.ShouldBe(0),
            () => problem.ShouldBe(string.Join("\n", "abcd".Select(f => $"{f}/mutate-report.json: it ended at 2026-12-26 00:00:00Z, which is still to come."))));
    }

    [Fact]
    public async Task A_report_that_ends_within_a_day_and_is_not_too_large_is_stored_with_its_text()
    {
        string file = Write("r.json", Report(s_now.AddDays(1)));

        bool stored = false;
        await Should.NotThrowAsync(async () => stored = await ImportAsync(file, new FileInfo(file).Length));

        Assert.Multiple(
            () => stored.ShouldBeTrue(),
            () => _saved.ShouldHaveSingleItem().UploadedAt.ShouldBe(s_now.AddDays(1)));
    }

    [Fact]
    public async Task A_report_that_is_too_large_or_cannot_be_read_is_not_stored()
    {
        string file = Write("r.json", Report(s_now)), none = Path.Combine(_root, "none.json"), other = Write("o.json", "{");
        long size = new FileInfo(file).Length;

        await Assert.MultipleAsync(
            async () => (await Should.ThrowAsync<ProjectException>(() => ImportAsync(file, size - 1))).Message.ShouldBe($"it is larger than {size - 1} bytes."),
            async () => (await Should.ThrowAsync<ProjectException>(() => ImportAsync(none))).Message.ShouldStartWith("it cannot be read: Could not find file"),
            async () => (await Should.ThrowAsync<ProjectException>(() => ImportAsync(other))).Message.ShouldStartWith("it is not a mutate.net report: "),
            async () => await _store.DidNotReceiveWithAnyArgs().SaveAsync(default!, Token));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(-1, true)]
    public async Task Only_a_newer_report_replaces_one(int milliseconds, bool stored)
    {
        var known = new ScorePoint(s_now.AddMilliseconds(milliseconds), "", 1, 1, 1, 0, 0, 0, 0, 0, 1, "1", 0, MutationScore.StopsCount);
        _store.GetHistoryAsync("app", "main", "", 1, Arg.Any<CancellationToken>()).Returns([known]);

        (await ImportAsync(Write("r.json", Report(s_now)))).ShouldBe(stored);

        _saved.Count.ShouldBe(stored ? 1 : 0);
    }

    [Fact]
    public async Task The_text_of_the_files_is_sent_as_far_as_the_limit_allows()
    {
        Write("Calc.csproj", "");
        Directory.CreateDirectory(Path.Combine(_root, "folder"));
        string report = Report(s_now, "none.cs", "folder", "half.cs", "large.cs", "rest.cs", "more.cs");
        int half = 100, rest = Encoding.UTF8.GetByteCount(report);
        string file = Write("r.json", report);
        Write("half.cs", new string('h', half));
        Write("large.cs", new string('l', rest + 1));
        Write("rest.cs", new string('r', rest));
        Write("more.cs", "m");

        await ImportAsync(file, half + rest);

        Dictionary<string, string> texts = ReportUploadDocument.Read(Encoding.UTF8.GetBytes(_saved.ShouldHaveSingleItem().Json)).Sources["Calc.csproj"];
        texts.Keys.ShouldBe(["half.cs", "rest.cs"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_project_whose_folder_is_not_there_does_not_keep_the_text_of_the_next()
    {
        JsonNode json = JsonNode.Parse(Report(s_now, "Calc.cs"))!;
        JsonNode elsewhere = json["projects"]![0]!.DeepClone();
        elsewhere["path"] = "/elsewhere/Other.csproj";
        json["projects"]!.AsArray().Insert(0, elsewhere);
        Write("Calc.csproj", "");
        Write("Calc.cs", "the text");

        await ImportAsync(Write("r.json", json.ToJsonString()));

        ReportUploadDocument.Read(Encoding.UTF8.GetBytes(_saved.ShouldHaveSingleItem().Json)).Sources["Calc.csproj"]["Calc.cs"].ShouldBe("the text");
    }

    [Fact]
    public void A_report_can_name_a_folder_as_its_project()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src", "web"));

        ReportImporter.ProjectFolder(_root, "/ci/src/web").ShouldBe(Path.Combine(_root, "src", "web"));
    }
}

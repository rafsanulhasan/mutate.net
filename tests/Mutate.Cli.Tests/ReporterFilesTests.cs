using System.Text;
using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.Cli.Tests;

public sealed class ReporterFilesTests
{
    [Fact]
    public async Task The_toon_and_pdf_reporters_write_their_files()
    {
        string folder = Directory.CreateTempSubdirectory("mutate-reporters-").FullName;
        try
        {
            MutationReport report = MutationReport.Create("1.0.0", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, []);

            List<string> paths = await CliApp.WriteReportsAsync(report, ["toon", "pdf"], folder, MutationThresholds.Default, (_, _) => null, _ => null, TestContext.Current.CancellationToken);

            Assert.Equal([Path.Combine(folder, "mutate-report.toon"), Path.Combine(folder, "mutate-report.pdf")], paths);
            byte[] toon = await File.ReadAllBytesAsync(paths[0], TestContext.Current.CancellationToken);
            Assert.StartsWith("tool: mutate.net\n", Encoding.UTF8.GetString(toon), StringComparison.Ordinal);
            byte[] pdf = await File.ReadAllBytesAsync(paths[1], TestContext.Current.CancellationToken);
            Assert.StartsWith("%PDF-1.7\n", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Every_reporter_writes_its_own_file()
    {
        using var box = new CliSandbox();
        MutationReport report = Fakes.Report(("Shop", [Fakes.Mutant(1, MutantStatus.Killed), Fakes.Mutant(2, MutantStatus.Survived)]));
        var thresholds = new MutationThresholds(90, 70, 0);
        static string? Read(ReportProject project, string file) => "class Shop\n{\n    bool Less(int a, int b) => a < b;\n}\n";
        string folder = box.PathOf("new", "folder");

        List<string> paths = await CliApp.WriteReportsAsync(report, ["json", "html", "markdown", "stryker", "toon", "github", "dashboard"], folder, thresholds, Read, _ => null, TestContext.Current.CancellationToken);

        Assert.Equal(["mutate-report.json", "mutate-report.html", "mutate-report.md", "mutation-report.json", "mutate-report.toon", "mutate-github-summary.md"], paths.Select(p => Path.GetRelativePath(folder, p)));
        Assert.Equal(paths.Order(StringComparer.Ordinal), Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal));
        Assert.Equal(await BytesAsync(s => report.WriteAsync(s, TestContext.Current.CancellationToken)), await File.ReadAllBytesAsync(paths[0], TestContext.Current.CancellationToken));
        Assert.Equal(ReportFormats.Html(report, Read, thresholds), await File.ReadAllTextAsync(paths[1], TestContext.Current.CancellationToken));
        Assert.Equal(ReportFormats.Markdown(report, thresholds: thresholds), await File.ReadAllTextAsync(paths[2], TestContext.Current.CancellationToken));
        Assert.Equal(await BytesAsync(s => StrykerReport.Create(report, thresholds, Read).WriteAsync(s, TestContext.Current.CancellationToken)), await File.ReadAllBytesAsync(paths[3], TestContext.Current.CancellationToken));
        Assert.Equal(ToonReport.Create(report, thresholds), await File.ReadAllTextAsync(paths[4], TestContext.Current.CancellationToken));
        Assert.Equal(GitHubReporter.Summary(report, thresholds), await File.ReadAllTextAsync(paths[5], TestContext.Current.CancellationToken));
    }

    private static async Task<byte[]> BytesAsync(Func<Stream, Task> write)
    {
        using var stream = new MemoryStream();
        await write(stream);
        return stream.ToArray();
    }
}

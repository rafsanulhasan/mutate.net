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
}

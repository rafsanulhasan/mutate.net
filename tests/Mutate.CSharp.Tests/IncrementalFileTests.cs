using System.Diagnostics;
using System.Text.Json;
using MutateNet.Cli;

namespace MutateNet.CSharp.Tests;

/// <summary>The portable incremental file: options, and end to end on copies of tests/fixtures/Calculator.</summary>
public sealed class IncrementalFileTests(ITestOutputHelper log) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-incremental-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A test host may still hold a file for a moment.
        }
    }

    [Fact]
    public void The_file_is_off_by_default_and_turned_on_by_the_options_or_mutate_json()
    {
        string base_ = Path.Combine(_root, "repo");

        Assert.Null(CliApp.ResolveIncrementalFile(CommandLine.Parse([]), new MutateConfig(), base_));
        Assert.Equal(Path.Combine(base_, "mutate-incremental.json"), CliApp.ResolveIncrementalFile(CommandLine.Parse(["--incremental"]), new MutateConfig(), base_));
        Assert.Equal(Path.Combine(base_, "mutate-incremental.json"), CliApp.ResolveIncrementalFile(CommandLine.Parse([]), new MutateConfig { Incremental = true }, base_));
        Assert.Equal(Path.Combine(base_, "ci", "inc.json"), CliApp.ResolveIncrementalFile(CommandLine.Parse([]), new MutateConfig { IncrementalFile = "ci/inc.json" }, base_));
        Assert.Null(CliApp.ResolveIncrementalFile(CommandLine.Parse([]), new MutateConfig { Incremental = false, IncrementalFile = "ci/inc.json" }, base_));
        Assert.Null(CliApp.ResolveIncrementalFile(CommandLine.Parse(["--no-incremental"]), new MutateConfig { Incremental = true }, base_));
        Assert.Equal(Path.GetFullPath("x.json"), CliApp.ResolveIncrementalFile(CommandLine.Parse(["--incremental-file", "x.json"]), new MutateConfig(), base_));
    }

    [Fact]
    public void A_stryker_baseline_becomes_incremental()
    {
        using JsonDocument document = JsonDocument.Parse("""{ "stryker-config": { "baseline": { "enabled": true, "provider": "Disk" } } }""");

        StrykerConfig.ImportResult result = StrykerConfig.Import(document.RootElement, _root);

        Assert.True(result.Config.Incremental);
        Assert.Contains(result.Notes, n => n.StartsWith("baseline: mapped to incremental", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Verdicts_carry_over_to_a_copy_at_another_path_and_only_changed_code_is_retested()
    {
        string first = CopySample(Path.Combine(_root, "first"));
        (string firstOutput, TimeSpan firstTime) = await RunAsync(first, "--incremental");
        string file = Path.Combine(first, "mutate-incremental.json");
        Assert.True(File.Exists(file), firstOutput);
        string written = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(_root, written, StringComparison.Ordinal);
        Report firstReport = await ReadReportAsync(first);
        Assert.Equal(0, firstReport.Reused);
        Assert.True(firstReport.Cacheable > 10, firstOutput);

        // A fresh clone elsewhere: the sources and the incremental file, no output folder, bin or obj.
        string second = CopySample(Path.Combine(_root, "elsewhere", "clone"));
        File.Copy(file, Path.Combine(second, "mutate-incremental.json"));
        (string secondOutput, TimeSpan secondTime) = await RunAsync(second, "--incremental");
        Report secondReport = await ReadReportAsync(second);
        Assert.Equal(firstReport.Cacheable, secondReport.Reused);
        Assert.Contains($"{secondReport.Reused} verdicts reused, 0 tested", secondOutput, StringComparison.Ordinal);
        Assert.Equal(firstReport.Statuses, secondReport.Statuses);
        Assert.Equal(written, await File.ReadAllTextAsync(Path.Combine(second, "mutate-incremental.json"), TestContext.Current.CancellationToken));

        // One line changes: only the mutants of that member run again.
        string calc = Path.Combine(second, "Calculator", "Calculator.cs");
        string source = await File.ReadAllTextAsync(calc, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(calc, source.Replace("=> a + b;", "=> b + a;", StringComparison.Ordinal), TestContext.Current.CancellationToken);
        (string thirdOutput, TimeSpan thirdTime) = await RunAsync(second, "--incremental");
        Report thirdReport = await ReadReportAsync(second);
        Assert.Equal(["Calculator.cs:5"], thirdReport.Retested);
        Assert.Equal(firstReport.Cacheable - 1, thirdReport.Reused);
        Assert.Contains("1 of 2 mutated files changed", thirdOutput, StringComparison.Ordinal);

        // --force retests everything and still writes the file.
        (string forceOutput, _) = await RunAsync(second, "--incremental", "--force");
        Report forced = await ReadReportAsync(second);
        Assert.Equal(0, forced.Reused);
        Assert.Contains("0 verdicts reused", forceOutput, StringComparison.Ordinal);

        log.WriteLine($"first run {firstTime.TotalSeconds:F1} s, copy with all reused {secondTime.TotalSeconds:F1} s, one line changed {thirdTime.TotalSeconds:F1} s");
    }

    private static string CopySample(string target)
    {
        string samples = Path.Combine(RepositoryRoot(), "tests", "fixtures");
        foreach (string project in new[] { "Calculator", "Calculator.Tests" })
        {
            foreach (string path in Directory.EnumerateFiles(Path.Combine(samples, project), "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(samples, path);
                if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
                {
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(target, relative))!);
                File.Copy(path, Path.Combine(target, relative));
            }
        }

        File.Copy(Path.Combine(samples, "Directory.Build.props"), Path.Combine(target, "Directory.Build.props"));
        File.Copy(Path.Combine(samples, "Directory.Packages.props"), Path.Combine(target, "Directory.Packages.props"));
        return target;
    }

    private static async Task<(string Output, TimeSpan Elapsed)> RunAsync(string directory, params string[] extra)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        long start = Stopwatch.GetTimestamp();
        int exit = await CliApp.RunAsync(
            [
                "--project", Path.Combine(directory, "Calculator", "Calculator.csproj"),
                "--output", Path.Combine(directory, ".mutate"),
                "--incremental-file", Path.Combine(directory, "mutate-incremental.json"),
                "--concurrency", "2",
                "--reporter", "json",
                .. extra,
            ],
            "dotnet mutate", output, error, TestContext.Current.CancellationToken);
        TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
        Assert.True(exit == CliApp.Success, $"exit {exit}{Environment.NewLine}{output}{Environment.NewLine}{error}");
        return (output.ToString(), elapsed);
    }

    private sealed record Report(int Reused, int Cacheable, IReadOnlyList<string> Retested, IReadOnlyList<string> Statuses);

    private static async Task<Report> ReadReportAsync(string directory)
    {
        using JsonDocument document = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory, ".mutate", "mutate-report.json")));
        var mutants = document.RootElement.GetProperty("projects").EnumerateArray()
            .SelectMany(p => p.GetProperty("files").EnumerateArray())
            .SelectMany(f => f.GetProperty("mutants").EnumerateArray().Select(m => (File: f.GetProperty("path").GetString()!, Mutant: m)))
            .ToList();
        string Status(JsonElement m) => m.GetProperty("status").GetString()!;
        bool Cacheable(JsonElement m) => Status(m) is "Killed" or "Survived"
            || (Status(m) == "Timeout" && m.TryGetProperty("statusReason", out JsonElement r) && r.GetString()!.StartsWith("Hit limit", StringComparison.Ordinal));
        return new Report(
            mutants.Count(m => m.Mutant.GetProperty("reused").GetBoolean()),
            mutants.Count(m => Cacheable(m.Mutant)),
            [.. mutants.Where(m => Cacheable(m.Mutant) && !m.Mutant.GetProperty("reused").GetBoolean())
                .Select(m => $"{m.File}:{m.Mutant.GetProperty("location").GetProperty("startLine").GetInt32()}")],
            [.. mutants.Select(m => $"{m.Mutant.GetProperty("key").GetString()} {Status(m.Mutant)}").Order(StringComparer.Ordinal)]);
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root.");
    }
}

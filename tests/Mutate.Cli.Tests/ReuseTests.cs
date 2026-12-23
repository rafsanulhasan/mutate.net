using System.Diagnostics;
using MutateNet.Core;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>Verdicts that a run takes over from an earlier one: the result cache, the incremental file, --force and --since.</summary>
public sealed class ReuseTests : IDisposable
{
    private readonly CliSandbox _cli = new();

    public ReuseTests()
    {
        _cli.WriteShop();
        _cli.Module.Build = request => Result(request, "csharp", Mutant(1), Mutant(2, file: "Other.cs"));
        _cli.Write("src/Shop/Other.cs", "class Other;\n");
        _cli.Runner.Coverage = () => new CoverageResult(
            [
                Test("ShopTests.Compares", 1) with { Fingerprint = "f", SourceFile = _cli.PathOf("tests", "Shop.Tests", "ShopTests.cs") },
                Test("ShopTests.Others", 2) with { Fingerprint = "g" },
            ],
            []);
    }

    public void Dispose() => _cli.Dispose();

    private Task<(int Exit, string Output, string Error)> RunAsync(params string[] args) =>
        _cli.RunAsync(["--project", "src/Shop/Shop.csproj", "--concurrency", "1", "--reporter", "json", .. args]);

    private static string TestsLine(string output) => output.Split('\n').Single(l => l.StartsWith("Tests ", StringComparison.Ordinal));

    private static string[] Notes(string output) => [.. output.Split('\n').Where(l => l.StartsWith("Incremental", StringComparison.Ordinal) || l.StartsWith("--", StringComparison.Ordinal))];

    [Fact]
    public async Task A_second_run_reuses_the_verdicts_of_the_first()
    {
        (_, string first, _) = await RunAsync();
        (_, string second, _) = await RunAsync();
        (_, string without, _) = await RunAsync("--no-result-cache");

        Assert.Equal("Tests     2, 2 mutants tested, 0 reused from earlier runs", TestsLine(first));
        Assert.Equal("Tests     2, 0 mutants tested, 2 reused from earlier runs", TestsLine(second));
        Assert.Equal("Tests     2, 2 mutants tested, 0 reused from earlier runs", TestsLine(without));
        Assert.True(File.Exists(_cli.PathOf(".mutate", "mutate-cache.json")));
        Assert.Empty(Notes(first + second + without));
    }

    [Fact]
    public async Task Without_a_result_cache_none_is_written()
    {
        await RunAsync("--no-result-cache");

        Assert.False(File.Exists(_cli.PathOf(".mutate", "mutate-cache.json")));
    }

    [Fact]
    public async Task Force_tests_everything_and_saves_the_verdicts()
    {
        await RunAsync();
        (_, string forced, _) = await RunAsync("--force");
        (_, string after, _) = await RunAsync();

        Assert.Equal(["--force: testing every mutant; earlier results are not reused"], Notes(forced));
        Assert.Equal("Tests     2, 2 mutants tested, 0 reused from earlier runs", TestsLine(forced));
        Assert.Equal("Tests     2, 0 mutants tested, 2 reused from earlier runs", TestsLine(after));
    }

    [Fact]
    public async Task The_incremental_file_says_what_it_reuses_and_which_files_changed()
    {
        (_, string first, _) = await RunAsync("--incremental");
        Assert.Equal(
            [
                "Incremental file: mutate-incremental.json not found; testing every mutant; it is written at the end",
                "Incremental file: wrote mutate-incremental.json: 0 verdicts reused, 2 tested",
            ],
            Notes(first));

        Directory.Delete(_cli.PathOf(".mutate"), recursive: true);
        _cli.Write("src/Shop/Other.cs", "class Other { }\n");
        (_, string second, _) = await RunAsync("--incremental");
        Assert.Equal(
            [
                "Incremental file: mutate-incremental.json has 2 verdicts; 1 of 2 mutated files changed since it was written",
                "Incremental file: wrote mutate-incremental.json: 2 verdicts reused, 0 tested",
            ],
            Notes(second));

        (_, string forced, _) = await RunAsync("--incremental", "--force");
        Assert.Equal(
            [
                "Incremental file: --force, testing every mutant and writing a fresh mutate-incremental.json",
                "Incremental file: wrote mutate-incremental.json: 0 verdicts reused, 2 tested",
            ],
            Notes(forced));
    }

    [Fact]
    public async Task A_first_incremental_run_starts_from_the_local_cache()
    {
        await RunAsync();
        string elsewhere = Path.Combine(Path.GetTempPath(), Path.GetFileName(_cli.Root) + ".json");
        try
        {
            (_, string output, _) = await RunAsync("--incremental-file", elsewhere);

            Assert.Equal(
                [
                    $"Incremental file: {_cli.Plain(elsewhere)} not found; starting from the local cache (2 verdicts); it is written at the end",
                    $"Incremental file: wrote {_cli.Plain(elsewhere)}: 2 verdicts reused, 0 tested",
                ],
                Notes(output));
        }
        finally
        {
            File.Delete(elsewhere);
        }
    }

    [Fact]
    public async Task An_incremental_file_without_verdicts_is_used_as_it_is()
    {
        await RunAsync();
        _cli.Write("inc.json", "{}");

        (_, string output, _) = await RunAsync("--incremental-file", "inc.json");

        Assert.Equal("Incremental file: inc.json has 0 verdicts; 2 of 2 mutated files changed since it was written", Notes(output)[0]);
    }

    [Fact]
    public async Task No_result_cache_and_incremental_exclude_each_other()
    {
        (int exit, _, string error) = await RunAsync("--no-result-cache", "--incremental");

        Assert.Equal(CliApp.UsageError, exit);
        Assert.Equal("--no-result-cache and --incremental cannot be used together. Use --force to retest everything and write a fresh incremental file.\n", error);
    }

    private void Git(params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = _cli.Root, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in (string[])["-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "core.autocrlf=false", "-c", "commit.gpgsign=false", .. args])
        {
            info.ArgumentList.Add(arg);
        }

        using Process process = Process.Start(info)!;
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error);
    }

    [Fact]
    public async Task Since_tests_only_mutants_in_changed_files_or_covered_by_changed_tests()
    {
        _cli.Write(".gitignore", ".mutate/\n");
        Git("init", "-q");
        Git("add", ".");
        Git("commit", "-q", "-m", "first");

        (_, string unchanged, _) = await RunAsync("--since", "HEAD");
        Assert.Equal("Tests     2, 0 mutants tested, 0 reused from earlier runs, 2 unchanged and skipped", TestsLine(unchanged));

        _cli.Write("src/Shop/Other.cs", "class Other { }\n");
        (_, string source, _) = await RunAsync("--since", "HEAD");
        Assert.Equal("Tests     2, 1 mutants tested, 0 reused from earlier runs, 1 unchanged and skipped", TestsLine(source));
        Assert.Equal(2, Assert.Single(_cli.Runner.Runs).Mutant);
        Assert.Contains("Not changed since HEAD, and no earlier result applies.", _cli.Read(".mutate/mutate-report.json"), StringComparison.Ordinal);

        Git("add", ".");
        Git("commit", "-q", "-m", "second");
        // An untracked test file, found through the config.
        _cli.Write("tests/Shop.Tests/ShopTests.cs", "class ShopTests;\n");
        _cli.Write("mutate.json", """{ "since": "HEAD" }""");
        _cli.Runner.Runs.Clear();
        (_, string test, _) = await RunAsync("--force");
        Assert.Equal("Tests     2, 1 mutants tested, 0 reused from earlier runs, 1 unchanged and skipped", TestsLine(test));
        Assert.Equal(1, Assert.Single(_cli.Runner.Runs).Mutant);
    }

    [Fact]
    public async Task Since_an_unknown_ref_is_a_usage_error()
    {
        Git("init", "-q");

        (int exit, _, string error) = await RunAsync("--since", "nope");

        Assert.Equal(CliApp.UsageError, exit);
        Assert.StartsWith("--since nope: git diff --name-only --no-renames nope -- failed: fatal: ", error, StringComparison.Ordinal);
    }
}

using System.Text.Json;
using MutateNet.Cli;

namespace MutateNet.CSharp.Tests;

/// <summary>--test-filter on the command line and end to end on tests/fixtures/Calculator.</summary>
public sealed class TestFilterOptionTests : IDisposable
{
    private readonly string _output = Path.Combine(Path.GetTempPath(), "mutate-filter-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_output))
        {
            Directory.Delete(_output, recursive: true);
        }
    }

    private static string Calculator => Path.Combine(RepositoryRoot(), "tests", "fixtures", "Calculator", "Calculator.csproj");

    [Theory]
    [InlineData("--test-filter")]
    [InlineData("--test-case-filter")]
    public void Strykers_name_is_an_alias(string option)
    {
        CommandLine commandLine = CommandLine.Parse(["run", option, "Category=Fast"]);

        Assert.Empty(commandLine.Errors);
        Assert.Equal("Category=Fast", commandLine.Value("--test-filter"));
    }

    [Fact]
    public async Task A_malformed_filter_is_a_usage_error_before_anything_builds()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exit = await CliApp.RunAsync(["run", "--project", Calculator, "--output", _output, "--test-filter", "(Category=Fast"], "dotnet mutate", output, error, TestContext.Current.CancellationToken);

        Assert.Equal(CliApp.UsageError, exit);
        Assert.Contains("is not closed", error.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(_output));
    }

    [Fact]
    public void Progress_shows_the_time_left()
    {
        Assert.Equal("0/40 mutants tested (0%), 0s elapsed", CliApp.MutantProgressLine(0, 40, TimeSpan.Zero));
        Assert.Equal("10/40 mutants tested (25%), 1m00s elapsed, about 3m00s left", CliApp.MutantProgressLine(10, 40, TimeSpan.FromMinutes(1)));
        Assert.Equal("40/40 mutants tested (100%), 1h05m elapsed", CliApp.MutantProgressLine(40, 40, TimeSpan.FromMinutes(65)));
    }

    [Fact]
    public async Task A_filtered_run_tests_mutants_with_the_selected_tests_only()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exit = await CliApp.RunAsync(
            ["run", "--project", Calculator, "--output", _output, "--reporter", "json", "--no-result-cache", "--concurrency", "1", "--test-filter", "FullyQualifiedName~Divide"],
            "dotnet mutate",
            output,
            error,
            TestContext.Current.CancellationToken);

        Assert.True(exit == CliApp.Success, output + Environment.NewLine + error);
        Assert.Contains("--test-filter selected 2 of 7 tests", output.ToString(), StringComparison.Ordinal);
        using JsonDocument report = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(_output, "mutate-report.json"), TestContext.Current.CancellationToken));
        JsonElement[] mutants = [.. report.RootElement.GetProperty("projects")[0].GetProperty("files").EnumerateArray()
            .Where(f => f.GetProperty("path").GetString() == "Calculator.cs")
            .SelectMany(f => f.GetProperty("mutants").EnumerateArray())];
        // Divide (lines 9-15) is tested; Add (line 5) is reached by no selected test.
        Assert.Contains(mutants, m => Line(m) is >= 9 and <= 15 && Status(m) == "Killed");
        Assert.All(mutants.Where(m => Line(m) == 5), m => Assert.Equal("NoCoverage", Status(m)));
        Assert.All(mutants.Where(m => m.TryGetProperty("killingTest", out JsonElement t) && t.ValueKind == JsonValueKind.String),
            m => Assert.Contains("Divide", m.GetProperty("killingTest").GetString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_filter_that_matches_no_test_fails_with_a_clear_message()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exit = await CliApp.RunAsync(
            ["run", "--project", Calculator, "--output", _output, "--reporter", "json", "--concurrency", "1", "--test-filter", "Category=NoSuchCategory"],
            "dotnet mutate",
            output,
            error,
            TestContext.Current.CancellationToken);

        Assert.Equal(CliApp.UsageError, exit);
        Assert.Contains("matches none of the 7 tests found", error.ToString(), StringComparison.Ordinal);
    }

    private static int Line(JsonElement mutant) => mutant.GetProperty("location").GetProperty("startLine").GetInt32();

    private static string? Status(JsonElement mutant) => mutant.GetProperty("status").GetString();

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

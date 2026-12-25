using MutateNet.Core;

namespace MutateNet.Cli.Tests;

/// <summary>End to end on tests/fixtures/VsTest/Pricing.Settings.Tests, whose tests fail without the .runsettings file that the project names.</summary>
public sealed class RunSettingsRunTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-settings-run-").FullName;

    public RunSettingsRunTests()
    {
        SolutionSample.CopySample(_root, "VsTest");
        File.WriteAllText(PathOf("VsTest", "Pricing.slnx"), """<Solution><Project Path="Pricing/Pricing.csproj" /><Project Path="Pricing.Settings.Tests/Pricing.Settings.Tests.csproj" /></Solution>""");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A test host may still hold a file for a moment; the temp folder is cleaned up eventually.
        }
    }

    private string PathOf(params string[] parts) => Path.Combine([_root, .. parts]);

    private async Task<(int Exit, string Output, string Error)> RunAsync(bool solution, params string[] more)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        string[] what = solution
            ? ["--solution", PathOf("VsTest", "Pricing.slnx")]
            : ["--project", PathOf("VsTest", "Pricing", "Pricing.csproj"), "-t", PathOf("VsTest", "Pricing.Settings.Tests", "Pricing.Settings.Tests.csproj")];
        int exit = await CliApp.RunAsync(["run", .. what, "--output", PathOf("out"), "--reporter", "json", "--concurrency", "2", .. more], "dotnet mutate", output, error, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Tests_run_with_the_settings_that_their_project_names(bool solution, bool testingPlatform)
    {
        (int exit, string output, string error) = await RunAsync(solution, "--property", $"UseTestingPlatform={(testingPlatform ? "true" : "false")}");

        Assert.True(exit == CliApp.Success, output + error);
        Assert.Contains("Pricing.Settings.Tests: settings from pricing.runsettings, which the project names", output, StringComparison.Ordinal);
        Assert.Contains("TestCaseFilter of pricing.runsettings selected 3 of 4 tests", output, StringComparison.Ordinal);
        await using FileStream stream = File.OpenRead(PathOf("out", "mutate-report.json"));
        MutationReport report = (await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken))!;
        Mutant steps = report.Projects.Single(p => p.Name == "Pricing").Files.SelectMany(f => f.Mutants).First(m => m.OriginalText == "left > 0" && m.ReplacementText == "left <= 0");
        // The test is inconclusive then, which only the MSTest section of the file makes a failure.
        Assert.Equal(MutantStatus.Killed, steps.Status);
        // The results folder of the file belongs to dotnet test.
        Assert.False(Directory.Exists(PathOf("VsTest", "Pricing.Settings.Tests", "TestResults")));
    }

    [Fact]
    public async Task Without_the_settings_the_tests_fail()
    {
        (int exit, _, string error) = await RunAsync(solution: false, "--runsettings", "none");

        Assert.Equal(CliApp.Failure, exit);
        Assert.Contains("Fails_and_is_filtered_out", error, StringComparison.Ordinal);
    }
}

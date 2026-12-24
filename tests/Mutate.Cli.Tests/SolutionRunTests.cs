using System.Diagnostics;
using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.Cli.Tests;

/// <summary>A built copy of tests/fixtures/Solution: two libraries, a test project each and one that covers both.</summary>
public sealed class SolutionSample : IAsyncLifetime
{
    public string Root { get; } = Directory.CreateTempSubdirectory("mutate-solution-").FullName;

    public string Solution => Path.Combine(Root, "Solution", "Solution.slnx");

    public async ValueTask InitializeAsync()
    {
        CopySample(Root);
        await RunAsync("dotnet", $"build \"{Solution}\" -nologo -v q");
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A test host may still hold a file for a moment; the temp folder is cleaned up eventually.
        }
        catch (UnauthorizedAccessException)
        {
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Copies tests/fixtures/Solution (or another sample folder) and the samples' build settings under <paramref name="root"/>.</summary>
    public static void CopySample(string root, string sample = "Solution")
    {
        string samples = Path.Combine(RepositoryRoot(), "tests", "fixtures");
        foreach (string file in new[] { "Directory.Build.props", "Directory.Packages.props" })
        {
            File.Copy(Path.Combine(samples, file), Path.Combine(root, file), overwrite: true);
        }

        string source = Path.Combine(samples, sample);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or ".mutate"))
            {
                continue;
            }

            string target = Path.Combine(root, sample, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    public static string RepositoryRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "mutate.net.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root.");
    }

    private static async Task RunAsync(string file, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(file, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, $"{file} {arguments} failed:\n{await stdout}\n{await stderr}");
    }
}

/// <summary>End to end: <c>run --solution</c> on tests/fixtures/Solution.</summary>
public sealed class SolutionRunTests(SolutionSample sample) : IClassFixture<SolutionSample>
{
    private static async Task<(int Exit, string Output, string Error)> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = await CliApp.RunAsync(args, "dotnet mutate", output, error, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString());
    }

    private static async Task<MutationReport> ReadReportAsync(string outputDirectory)
    {
        await using FileStream stream = File.OpenRead(Path.Combine(outputDirectory, "mutate-report.json"));
        return (await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken))!;
    }

    private static IEnumerable<Mutant> MutantsOf(MutationReport report, string project) =>
        report.Projects.Single(p => p.Name == project).Files.SelectMany(f => f.Mutants);

    [Fact]
    public async Task Mutates_every_project_of_the_solution_into_one_report()
    {
        string outputDirectory = Path.Combine(sample.Root, "out-all");

        (int exit, string output, string error) = await RunAsync(
            "run", "--solution", sample.Solution, "--output", outputDirectory, "--concurrency", "2", "--no-result-cache", "-r", "json,markdown,stryker");

        Assert.True(exit == CliApp.Success, output + error);
        MutationReport report = await ReadReportAsync(outputDirectory);
        Assert.Equal(["Geometry", "Pricing"], report.Projects.Select(p => p.Name));
        Assert.All(report.Projects, p => Assert.Empty(p.Errors));
        Mutant[] all = [.. report.Projects.SelectMany(p => p.Files.SelectMany(f => f.Mutants))];
        // Ids are unique across the solution: the test hosts load both mutated assemblies at once.
        Assert.Equal(all.Length, all.Select(m => m.Id).Distinct().Count());
        Assert.Equal(report.Score.Total + report.Score.NotCounted, all.Length);
        // Perimeter is tested only by Shop.Tests, which covers both projects.
        Assert.Contains(MutantsOf(report, "Geometry"), m => m.OriginalText == "width + height" && m.Status == MutantStatus.Killed);
        // Label's "price > 100" has no test at the boundary.
        Assert.Contains(MutantsOf(report, "Pricing"), m => m.OriginalText == "price > 100" && m.Status == MutantStatus.Survived);
        // Geometry.Tests never loads Pricing, so its mutants are covered by Pricing.Tests and Shop.Tests only.
        Assert.DoesNotContain(MutantsOf(report, "Pricing"), m => m.KillingTest?.StartsWith("Geometry.Tests", StringComparison.Ordinal) == true);
        Assert.Contains("Geometry", output, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(outputDirectory, "mutate-report.md")));
        Assert.True(File.Exists(Path.Combine(outputDirectory, StrykerReport.FileName)));
    }

    [Fact]
    public async Task The_project_filter_leaves_projects_out()
    {
        string outputDirectory = Path.Combine(sample.Root, "out-filter");

        (int exit, string output, string error) = await RunAsync(
            "run", "--project", sample.Solution, "--output", outputDirectory, "--project-filter", "!src/Pricing/**", "--no-test");

        Assert.True(exit == CliApp.Success, output + error);
        MutationReport report = await ReadReportAsync(outputDirectory);
        Assert.Equal(["Geometry"], report.Projects.Select(p => p.Name));
    }

    [Fact]
    public async Task A_project_whose_tests_fail_is_reported_and_the_others_still_run()
    {
        string root = Directory.CreateTempSubdirectory("mutate-solution-failing-").FullName;
        try
        {
            SolutionSample.CopySample(root);
            File.WriteAllText(Path.Combine(root, "Solution", "tests", "Pricing.Tests", "BrokenTests.cs"), """
                namespace Pricing.Tests;

                public class BrokenTests
                {
                    [Fact]
                    public void Fails_without_any_mutant() => Assert.Equal(1, 2);
                }
                """);
            string outputDirectory = Path.Combine(root, "out");

            (int exit, string output, string error) = await RunAsync(
                "run", "--solution", Path.Combine(root, "Solution", "Solution.slnx"), "--output", outputDirectory, "--concurrency", "2", "--break-at", "1");

            Assert.True(exit == CliApp.Failure, output + error);
            MutationReport report = await ReadReportAsync(outputDirectory);
            Assert.Empty(report.Projects.Single(p => p.Name == "Geometry").Errors);
            Assert.Contains(MutantsOf(report, "Geometry"), m => m.Status == MutantStatus.Killed);
            string pricingError = Assert.Single(report.Projects.Single(p => p.Name == "Pricing").Errors);
            Assert.Contains("Pricing.Tests", pricingError, StringComparison.Ordinal);
            Assert.Contains("Fails_without_any_mutant", pricingError, StringComparison.Ordinal);
            // Shop.Tests still tests Pricing.
            Assert.Contains(MutantsOf(report, "Pricing"), m => m.Status == MutantStatus.Killed);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}

public sealed class FindSolutionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-find-sln-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string? Find(MutateConfig config, params string[] args) =>
        CliApp.FindSolution(CommandLine.Parse(args), config, _root, _root);

    [Fact]
    public void Takes_the_solution_from_the_command_line_the_project_option_or_the_config()
    {
        Assert.Equal(Path.Combine(_root, "a.slnx"), Find(new MutateConfig(), "--solution", "a.slnx"));
        Assert.Equal(Path.Combine(_root, "b.sln"), Find(new MutateConfig(), "--project", "b.sln"));
        Assert.Equal(Path.Combine(_root, "c.slnx"), Find(new MutateConfig { Solution = "c.slnx" }));
        Assert.Null(Find(new MutateConfig { Solution = "c.slnx" }, "--project", "x.csproj"));
    }

    [Fact]
    public void Uses_the_folders_only_solution_when_there_is_no_single_project()
    {
        File.WriteAllText(Path.Combine(_root, "app.slnx"), "<Solution />");
        Assert.Equal(Path.Combine(_root, "app.slnx"), Find(new MutateConfig()));

        File.WriteAllText(Path.Combine(_root, "app.csproj"), "<Project />");
        Assert.Null(Find(new MutateConfig()));
    }

    [Fact]
    public void Matches_the_project_filter_against_the_path_and_the_name()
    {
        Func<string, bool> filter = SolutionRun.ProjectFilter(["src/**", "!*.Legacy"], _root);

        Assert.True(filter(Path.Combine(_root, "src", "Shop", "Shop.csproj")));
        Assert.False(filter(Path.Combine(_root, "src", "Old", "Shop.Legacy.csproj")));
        Assert.False(filter(Path.Combine(_root, "tools", "Gen", "Gen.csproj")));
        Assert.True(SolutionRun.ProjectFilter([], _root)(Path.Combine(_root, "tools", "Gen", "Gen.csproj")));
    }
}

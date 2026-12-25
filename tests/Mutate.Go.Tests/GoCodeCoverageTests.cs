using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Go.Tests;

/// <summary>The code coverage of a Go module, on tests/fixtures/go-calculator with the real go, and with fake programs.</summary>
public sealed class GoCodeCoverageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-go-coverage-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Work => Path.Combine(_root, "work");

    private static GoEngine Engine()
    {
        try
        {
            return GoEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }
    }

    [Fact]
    public async Task Lines_and_functions_are_those_the_tests_run()
    {
        ReportCoverage report = (await GoCodeCoverage.MeasureAsync(Engine(), HandEdits.Fixture("go-calculator"), MutationFilter.All, Work, TestContext.Current.CancellationToken)).ToReport();

        Assert.Equal("lines 93.3% (28/30) · branches not measured · methods 88.9% (8/9)", report.Text());
        Assert.Equal(GoCodeCoverage.NoBranches, report.Note);
        Assert.Equal(["calc.go", "stats/stats.go"], report.Files!.Select(f => f.Path));
        Assert.Equal(["46", "53"], report.Files![0].UncoveredLines);
    }

    [Fact]
    public async Task Only_files_that_take_part_are_reported()
    {
        MutationFilter filter = MutationFilter.All with { IncludeFiles = ["stats/*.go"], ExcludeMutators = ["arith.*"] };

        ReportCoverage report = (await GoCodeCoverage.MeasureAsync(Engine(), Path.Combine(HandEdits.Fixture("go-calculator"), "go.mod"), filter, Work, TestContext.Current.CancellationToken)).ToReport();

        Assert.Equal(["stats/stats.go"], report.Files!.Select(f => f.Path));
    }

    [Fact]
    public async Task Without_a_profile_the_reason_is_what_go_said()
    {
        using var go = new FakeCommand(new FakeAnswer { ExitCode = 1, Error = "go: no such module\n" });
        File.WriteAllText(Path.Combine(_root, "go.mod"), "module a\n");

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => GoCodeCoverage.MeasureAsync(new GoEngine("core", go.FilePath), _root, MutationFilter.All, Work, TestContext.Current.CancellationToken));

        Assert.Equal("go test -cover gave no figures: go: no such module", error.Message);
        Assert.Contains("-coverpkg=./...", Assert.Single(go.Calls).Arguments);
    }
}

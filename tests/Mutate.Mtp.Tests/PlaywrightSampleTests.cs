using MutateNet.Core;
using MutateNet.CSharp;

namespace MutateNet.Mtp.Tests;

/// <summary>
/// Mutates the web front end of the Calculator sample and runs its Playwright tests in a real browser against some of the
/// playwright.* mutants. Skipped when Playwright's Chromium is not installed.
/// </summary>
public sealed class PlaywrightSampleTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-mtp-playwright-").FullName;

    public void Dispose() => TestSandbox.TryDeleteDirectory(_root);

    private static bool HasBrowser()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string browsers = Environment.GetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH")
            ?? (OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ms-playwright")
                : OperatingSystem.IsMacOS() ? Path.Combine(home, "Library", "Caches", "ms-playwright")
                : Path.Combine(home, ".cache", "ms-playwright"));
        // The build that the sample's version of Playwright (1.63) starts.
        return Directory.Exists(Path.Combine(browsers, "chromium_headless_shell-1243"));
    }

    [Fact]
    public async Task A_browser_notices_what_a_component_test_does_not()
    {
        Assert.SkipUnless(HasBrowser(), "Playwright's Chromium is not installed: run playwright.ps1 install chromium of the sample.");
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string sample = Path.Combine(SampleFixture.FindRepositoryRoot(), "samples", "Calculator", "csharp");
        string tests = Path.Combine(sample, "Calculator.PlaywrightTests");
        string output = Path.Combine(_root, "tests-bin");
        await SampleFixture.RunAsync("dotnet", $"build \"{tests}\" -c Release -o \"{output}\" -nologo -v q");
        MutationFilter filter = TestLibraryMutators.Include(MutationFilter.All, TestLibraryMutators.Detect([tests]));
        MutationBuildResult build = await new CSharpLanguageModule().BuildAsync(
            new MutationBuildRequest(Path.Combine(sample, "Calculator.Web", "Calculator.Web.csproj"), Path.Combine(_root, "mutated"), filter), cancellationToken);
        Assert.Empty(build.Errors);
        Assert.DoesNotContain(build.Mutants, m => m.Status == MutantStatus.CompileError);
        (string Mutator, string Original, MutantStatus Status)[] expected =
        [
            ("playwright.page.hide-element", "<button type=\"submit\" aria-label=\"Work out\">", MutantStatus.Killed),
            ("playwright.page.disable-control", "<input", MutantStatus.Killed),
            ("playwright.page.change-label", "for=\"expression\"", MutantStatus.Killed),
            ("playwright.page.break-link", "href=\"/functions\"", MutantStatus.Killed),
            ("playwright.page.lose-role", "<h1", MutantStatus.Survived), // no test asks for a heading
        ];
        Mutant[] mutants = [.. expected.Select(e => build.Mutants.First(m => m.MutatorId == e.Mutator && m.OriginalText == e.Original && m.FilePath.EndsWith("CalculatorPage.razor", StringComparison.Ordinal)))];
        var waits = new List<PlaywrightTimeoutsResult>();

        await using (var runner = new MtpTestRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = Path.Combine(output, "Calculator.PlaywrightTests.dll"),
            MutatedAssemblyPath = build.ArtifactPath!,
            MutantCount = build.Mutants.Count,
            WorkingDirectory = Path.Combine(_root, "work"),
            Concurrency = 2,
            HitCountsVary = true,
            PlaywrightTimeoutSet = waits.Add,
        }))
        {
            await MutantScheduler.RunAsync(mutants, runner, new SchedulerOptions { Concurrency = 2, TimeoutBase = TimeSpan.FromSeconds(45) }, null, cancellationToken);
        }

        Assert.Equal([PlaywrightTimeoutsResult.Shortened], waits);
        Assert.Equal(expected.Select(e => (e.Mutator, e.Status)), mutants.Select(m => (m.MutatorId, m.Status)));
    }
}

using MutateNet.Core;
using MutateNet.CSharp;

namespace MutateNet.Mtp.Tests;

/// <summary>Builds the tests of tests/fixtures/RazorPages, which ask its pages over HTTP, mutates the pages (.cshtml files included) and runs the tests against them.</summary>
public sealed class RazorPagesSampleFixture : IAsyncLifetime
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-mtp-pages-").FullName;

    public string Pages { get; } = Path.Combine(SampleFixture.FindRepositoryRoot(), "tests", "fixtures", "RazorPages", "Shop.Pages");

    public MutationBuildResult Build { get; private set; } = null!;

    /// <summary>The same project again, now from the compiler inputs that the first build saved.</summary>
    public MutationBuildResult SecondBuild { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        string tests = Path.Combine(Path.GetDirectoryName(Pages)!, "Shop.Pages.Tests", "Shop.Pages.Tests.csproj");
        string output = Path.Combine(_root, "tests-bin");
        await SampleFixture.RunAsync("dotnet", $"build \"{tests}\" -c Release -o \"{output}\" -nologo -v q");

        Build = await new CSharpLanguageModule().BuildAsync(
            new MutationBuildRequest(Path.Combine(Pages, "Shop.Pages.csproj"), Path.Combine(_root, "mutated"), new MutationFilter { Profile = MutatorProfile.All }),
            CancellationToken.None);
        Assert.Empty(Build.Errors);
        SecondBuild = await new CSharpLanguageModule().BuildAsync(
            new MutationBuildRequest(Path.Combine(Pages, "Shop.Pages.csproj"), Path.Combine(_root, "mutated-again"), new MutationFilter { Profile = MutatorProfile.All }),
            CancellationToken.None);

        await using var runner = new MtpTestRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = Path.Combine(output, "Shop.Pages.Tests.dll"),
            MutatedAssemblyPath = Build.ArtifactPath!,
            MutantCount = Build.Mutants.Count,
            WorkingDirectory = Path.Combine(_root, "work"),
            Concurrency = 2,
        });
        await MutantScheduler.RunAsync(Build.Mutants, runner, new SchedulerOptions { Concurrency = 2 }, null, CancellationToken.None);
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return ValueTask.CompletedTask;
    }
}

public sealed class RazorPagesSampleTests(RazorPagesSampleFixture sample) : IClassFixture<RazorPagesSampleFixture>
{
    private Mutant Single(string file, string mutator, string original) =>
        Assert.Single(sample.Build.Mutants, m => m.FilePath == file && m.MutatorId == mutator && m.OriginalText == original);

    [Fact]
    public void Every_mutant_compiles_and_is_reported_at_its_place_in_the_source()
    {
        Assert.DoesNotContain(sample.Build.Mutants, m => m.Status is MutantStatus.CompileError or MutantStatus.RuntimeError or MutantStatus.Pending);
        Assert.Contains(sample.Build.Mutants, m => m.FilePath.EndsWith(".cshtml", StringComparison.Ordinal));
        foreach (IGrouping<string, Mutant> file in sample.Build.Mutants.GroupBy(m => m.FilePath))
        {
            string text = File.ReadAllText(Path.Combine(sample.Pages, file.Key));
            Assert.All(file, m => Assert.Equal(m.OriginalText, text.Substring(m.Location.SpanStart, m.Location.SpanLength)));
        }
    }

    [Fact]
    public void A_second_run_has_the_pages_too()
    {
        Assert.Empty(sample.SecondBuild.Errors);
        Assert.Equal(sample.Build.Mutants.Select(Describe), sample.SecondBuild.Mutants.Select(Describe));

        static string Describe(Mutant m) => $"{m.FilePath}:{m.Location.SpanStart} {m.MutatorId}";
    }

    [Theory]
    [InlineData("Pages/Index.cshtml", "razorpages.remove-output", "@product.Name")]
    [InlineData("Pages/Index.cshtml", "razorpages.skip-encoding", "@product.Name")]
    [InlineData("Pages/Index.cshtml", "razorpages.encode-raw", "@Html.Raw(\"<hr>\")")]
    [InlineData("Pages/Index.cshtml", "razorpages.skip-tag-helper", "<a")]
    [InlineData("Pages/Index.cshtml", "razorpages.remove-tag-helper-attribute", "asp-route-id=\"@product.Id\"")]
    [InlineData("Pages/Index.cshtml", "razorpages.remove-partial", "<partial")]
    [InlineData("Pages/Index.cshtml", "razorpages.remove-section", "@section Scripts")]
    [InlineData("Pages/Index.cshtml", "linq.min-to-max", "Model.Products.Min(p => p.Price)")]
    [InlineData("Pages/Shared/_Price.cshtml", "razorpages.remove-attribute", "class=\"price @(Model.Price > 10 ? \"high\" : \"low\")\"")]
    [InlineData("Pages/Shared/_Price.cshtml", "razorpages.remove-text", "EUR")]
    [InlineData("Pages/_ViewStart.cshtml", "string.to-empty", "\"_Layout\"")]
    [InlineData("Pages/Edit.cshtml", "razorpages.skip-tag-helper", "<form")]
    [InlineData("Pages/Edit.cshtml", "razorpages.remove-tag-helper-attribute", "asp-route-id=\"@Model.Input.Id\"")]
    [InlineData("Pages/Edit.cshtml.cs", "razorpages.skip-redirect", "RedirectToPage(\"Index\", new { saved = id })")]
    [InlineData("Pages/Edit.cshtml.cs", "razorpages.remove-route-values", "new { saved = id }")]
    public void What_the_tests_check_is_killed(string file, string mutator, string original) =>
        Assert.Equal(MutantStatus.Killed, Single(file, mutator, original).Status);

    [Theory]
    [InlineData("Pages/Index.cshtml", "razorpages.remove-attribute", "id=\"p-@product.Id\"")]
    [InlineData("Pages/Index.cshtml", "razorpages.skip-encoding", "@Model.Message")]
    [InlineData("Pages/Index.cshtml", "razorpages.remove-static-attribute", "role=\"status\"")]
    [InlineData("Pages/Edit.cshtml", "razorpages.skip-tag-helper", "<label")]
    [InlineData("Pages/Shared/_Layout.cshtml", "razorpages.skip-tag-helper", "<a")]
    public void What_they_do_not_check_survives(string file, string mutator, string original) =>
        Assert.Equal(MutantStatus.Survived, Single(file, mutator, original).Status);

    [Fact]
    public void Handlers_answer_in_another_way()
    {
        Mutant[] answers = [.. sample.Build.Mutants.Where(m => m.FilePath == "Pages/Edit.cshtml.cs" && m.MutatorId is "razorpages.page-instead-of-error" or "razorpages.redirect-instead-of-page")];

        // Nobody posts to a product that is not there.
        Assert.Equal([MutantStatus.Killed, MutantStatus.Killed, MutantStatus.NoCoverage, MutantStatus.Killed], answers.OrderBy(m => m.Location.StartLine).Select(m => m.Status));
    }
}

using MutateNet.Core;
using MutateNet.CSharp;

namespace MutateNet.Mtp.Tests;

/// <summary>Builds tests/fixtures/Blazor's bUnit tests, mutates its components (.razor files included) and runs the tests against them.</summary>
public sealed class BlazorSampleFixture : IAsyncLifetime
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-mtp-blazor-").FullName;

    public string Components { get; } = Path.Combine(SampleFixture.FindRepositoryRoot(), "tests", "fixtures", "Blazor", "Shop.Components");

    public MutationBuildResult Build { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        string tests = Path.Combine(Path.GetDirectoryName(Components)!, "Shop.Components.Tests", "Shop.Components.Tests.csproj");
        string output = Path.Combine(_root, "tests-bin");
        await SampleFixture.RunAsync("dotnet", $"build \"{tests}\" -c Release -o \"{output}\" -nologo -v q");

        Build = await new CSharpLanguageModule().BuildAsync(
            new MutationBuildRequest(Path.Combine(Components, "Shop.Components.csproj"), Path.Combine(_root, "mutated"), new MutationFilter { Profile = MutatorProfile.All }),
            CancellationToken.None);
        Assert.Empty(Build.Errors);

        await using var runner = new MtpTestRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = Path.Combine(output, "Shop.Components.Tests.dll"),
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

public sealed class BlazorSampleTests(BlazorSampleFixture sample) : IClassFixture<BlazorSampleFixture>
{
    private Mutant Single(string file, string mutator, string original) =>
        Assert.Single(sample.Build.Mutants, m => m.FilePath == file && m.MutatorId == mutator && m.OriginalText == original);

    [Fact]
    public void Every_mutant_compiles_and_is_reported_at_its_place_in_the_source()
    {
        Assert.DoesNotContain(sample.Build.Mutants, m => m.Status is MutantStatus.CompileError or MutantStatus.RuntimeError or MutantStatus.Pending);
        Assert.Contains(sample.Build.Mutants, m => m.FilePath.EndsWith(".razor", StringComparison.Ordinal));
        foreach (IGrouping<string, Mutant> file in sample.Build.Mutants.GroupBy(m => m.FilePath))
        {
            string text = File.ReadAllText(Path.Combine(sample.Components, file.Key));
            Assert.All(file, m => Assert.Equal(m.OriginalText, text.Substring(m.Location.SpanStart, m.Location.SpanLength)));
        }
    }

    [Theory]
    [InlineData("QuantityPicker.razor", "blazor.remove-event-handler", "@onclick=\"Increase\"")]
    [InlineData("QuantityPicker.razor", "blazor.remove-attribute", "disabled=\"@(Value >= Max)\"")]
    [InlineData("QuantityPicker.razor", "arith.plus-to-minus", "Value + 1")]
    [InlineData("CartList.razor", "blazor.remove-parameter", "Open=\"true\"")]
    [InlineData("CartList.razor", "blazor.remove-child-content", "<Panel")]
    [InlineData("CartList.razor", "blazor.remove-output", "@item.Name")]
    [InlineData("CartList.razor", "blazor.skip-state-has-changed", "StateHasChanged")]
    [InlineData("CheckoutForm.razor", "blazor.remove-event-handler", "OnValidSubmit=\"Submit\"")]
    [InlineData("CheckoutForm.razor", "blazor.remove-parameter", "Value=\"Currency\"")]
    [InlineData("NoteEditor.razor", "blazor.bind-one-way", "@bind=\"Text\"")]
    [InlineData("NoteEditor.razor", "blazor.skip-bind-after", "Save")]
    [InlineData("NoteEditor.razor", "blazor.skip-callback", "OnSave.InvokeAsync(Text)")]
    [InlineData("NoteEditor.razor", "blazor.remove-ref", "@ref=\"_help\"")]
    [InlineData("NoteEditor.razor", "blazor.should-render-false", "!Frozen")]
    public void What_the_bUnit_tests_check_is_killed(string file, string mutator, string original) =>
        Assert.Equal(MutantStatus.Killed, Single(file, mutator, original).Status);

    [Theory]
    [InlineData("QuantityPicker.razor", "blazor.remove-attribute", "disabled=\"@(Value <= 0)\"")]
    [InlineData("CartList.razor", "blazor.remove-parameter", "Max=\"10\"")]
    [InlineData("CartList.razor", "blazor.remove-key", "@key=\"item.Name\"")]
    [InlineData("NoteEditor.razor", "blazor.remove-event-handler", "@onclick=\"() => Clear()\"")]
    [InlineData("NoteEditor.razor", "blazor.remove-event-modifier", "@onkeydown:preventDefault")]
    [InlineData("NoteEditor.razor", "blazor.should-render-true", "!Frozen")]
    public void What_they_do_not_check_survives(string file, string mutator, string original) =>
        Assert.Equal(MutantStatus.Survived, Single(file, mutator, original).Status);
}

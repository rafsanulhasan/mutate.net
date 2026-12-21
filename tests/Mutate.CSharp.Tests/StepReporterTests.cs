using MutateNet.Cli;

namespace MutateNet.CSharp.Tests;

public sealed class StepReporterTests
{
    [Fact]
    public async Task Verbose_steps_are_stamped_and_say_how_long_they_took()
    {
        var output = new StringWriter();
        var steps = new StepReporter(output, verbose: true);

        int value = await steps.StepAsync("mutate.net 1.0: building X.csproj", () => Task.FromResult(42), TestContext.Current.CancellationToken);
        steps.Detail("detail");

        Assert.Equal(42, value);
        string[] lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.All(lines, l => Assert.Matches(@"^\[\s*\d+\.\ds\] ", l));
        Assert.Contains(lines, l => l.Contains("finished building X.csproj in ", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.EndsWith("  detail", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Quiet_steps_print_only_the_step()
    {
        var output = new StringWriter();
        var steps = new StepReporter(output, verbose: false);

        await steps.StepAsync("mutate.net 1.0: loading X.csproj", () => Task.FromResult(0), TestContext.Current.CancellationToken);
        steps.Detail("detail");

        Assert.Equal("mutate.net 1.0: loading X.csproj" + Environment.NewLine, output.ToString());
    }
}

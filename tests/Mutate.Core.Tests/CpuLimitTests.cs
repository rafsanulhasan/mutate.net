using System.Diagnostics;

namespace MutateNet.Core.Tests;

public sealed class CpuLimitTests
{
    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1.2, 1, 3)]
    [InlineData(10, 4, 44)]
    [InlineData(-1, 2, 2)]
    public void The_limit_is_out_of_reach_while_the_time_is_not_up(double timeout, int cores, int seconds) =>
        CpuLimit.Seconds(TimeSpan.FromSeconds(timeout), cores).ShouldBe((ulong)seconds);

    [Fact]
    public async Task Linux_ends_a_process_that_loops_on_after_its_time()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");
        // Of its own accord: nobody here stops it.
        using Process loops = Process.Start("sh", ["-c", "while :; do :; done"]);
        try
        {
            CpuLimit.Set(loops.Id, TimeSpan.Zero).ShouldBeTrue();
            string limits = await File.ReadAllTextAsync($"/proc/{loops.Id}/limits", TestContext.Current.CancellationToken);
            limits.Split('\n').Single(l => l.StartsWith("Max cpu time", StringComparison.Ordinal))
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)[3].ShouldBe($"{Environment.ProcessorCount}");

            if (Environment.ProcessorCount <= 8)
            {
                await Should.NotThrowAsync(() => loops.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(60)));
                loops.ExitCode.ShouldBeGreaterThan(128);
            }
        }
        finally
        {
            loops.Kill();
        }

        await loops.WaitForExitAsync(TestContext.Current.CancellationToken);
        CpuLimit.Set(loops.Id, TimeSpan.Zero).ShouldBeFalse();
    }

    [Fact]
    public void Other_systems_have_no_such_limit()
    {
        Assert.SkipWhen(OperatingSystem.IsLinux(), "Not on Linux");

        Should.NotThrow(() => CpuLimit.Set(Environment.ProcessId, TimeSpan.Zero)).ShouldBeFalse();
    }
}

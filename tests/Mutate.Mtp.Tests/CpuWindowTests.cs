using System.Diagnostics;

namespace MutateNet.Mtp.Tests;

public sealed class CpuWindowTests
{
    private static readonly TimeSpan s_second = TimeSpan.FromSeconds(1);

    [Fact]
    public void Utilization_is_the_cpu_time_used_since_the_start_over_all_cores()
    {
        var used = new Dictionary<int, TimeSpan> { [1] = TimeSpan.FromSeconds(10), [2] = TimeSpan.FromSeconds(20) };
        var window = new CpuWindow([1, 2, 2], new SteppingTime(2 * s_second), id => used.TryGetValue(id, out TimeSpan t) ? t : null);
        used[1] += 3 * s_second;
        used[2] += s_second;
        // Started later: all it used counts.
        used[3] = 2 * s_second;

        // 6 s of CPU time in 2 s. Process 4 is gone.
        Assert.Equal(3.0 / Environment.ProcessorCount, window.Utilization([1, 2, 2, 3, 4], 2, 1));
    }

    [Fact]
    public void A_process_gone_at_the_start_counts_from_zero()
    {
        TimeSpan? used = null;
        var window = new CpuWindow([1], new SteppingTime(s_second), _ => used);
        used = s_second;

        Assert.Equal(1.0 / Environment.ProcessorCount, window.Utilization([1], 2, 1));
    }

    [Theory]
    [InlineData(499, 2, 1, false)]
    [InlineData(500, 2, 1, true)]
    [InlineData(500, 1, 1, false)]
    [InlineData(500, 1, 0, false)]
    [InlineData(500, 2, 0, true)]
    [InlineData(500, 5, 3, false)]
    [InlineData(500, 6, 3, true)]
    public void A_window_that_is_short_or_saw_few_requests_says_nothing(int milliseconds, int requests, int hosts, bool says)
    {
        var window = new CpuWindow([1], new SteppingTime(TimeSpan.FromMilliseconds(milliseconds)), _ => TimeSpan.Zero);

        Assert.Equal(says ? 0.0 : null, window.Utilization([1], requests, hosts));
    }

    [Fact]
    public void The_cpu_time_of_a_process_is_read_unless_it_is_gone()
    {
        Assert.True(CpuWindow.CpuTime(Environment.ProcessId) > TimeSpan.Zero);
        using var process = new Testing.FakeCommand(new Testing.FakeAnswer());
        using Process ended = Process.Start(process.FilePath);
        ended.WaitForExit();

        Assert.Null(CpuWindow.CpuTime(ended.Id));
    }
}

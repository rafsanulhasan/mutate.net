using MutateNet.Mtp;
using Shouldly;

namespace MutateNet.Mtp.Tests;

public class HostStackOverflowTests
{
    private const int WindowsExitCode = unchecked((int)0xC00000FD);

    [Theory]
    [InlineData(WindowsExitCode, null, true)]
    [InlineData(134, "Stack overflow.\n   at Walk.Deeper(Int32)", true)]
    [InlineData(null, "Stack overflow.\n   at Walk.Deeper(Int32)", true)] // the end of the process shows later
    [InlineData(134, "Unhandled exception. System.InvalidOperationException", false)]
    [InlineData(0, null, false)]
    [InlineData(null, null, false)] // still there: it only closed the connection
    public async Task Tells_a_full_stack_from_other_crashes(int? exitCode, string? errors, bool expected) =>
        (await HostStack.OverflowedAsync(() => exitCode, () => errors)).ShouldBe(expected);

    [Theory]
    [InlineData(2_000, "", true)] // the first line is no longer there
    [InlineData(20, "", false)]
    [InlineData(2_000, "Done.", false)]
    public void Knows_a_full_stack_by_its_many_calls(int calls, string last, bool expected) =>
        HostStack.IsOverflow(string.Concat(Enumerable.Repeat("   at Walk.Deeper(Int32, Int32, Int32)\n", calls)) + last).ShouldBe(expected);

    [Fact]
    public async Task What_a_process_printed_last_can_arrive_after_its_end()
    {
        int looks = 0;

        (await HostStack.OverflowedAsync(() => 134, () => ++looks < 3 ? "" : "Stack overflow.")).ShouldBeTrue();
        looks.ShouldBe(3);
    }

    [Fact]
    public void A_crash_on_Windows_does_not_wait_for_a_report()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reports crashes");

        HostStack.EndWithoutReport();
        uint once = HostStack.GetErrorMode();
        HostStack.EndWithoutReport();

        Assert.Multiple(
            () => (once & HostStack.NoReport).ShouldBe(HostStack.NoReport),
            () => HostStack.GetErrorMode().ShouldBe(once, "what else is set stays"));
    }
}

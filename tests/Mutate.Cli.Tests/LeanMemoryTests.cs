using System.Runtime.CompilerServices;

namespace MutateNet.Cli.Tests;

public class LeanMemoryTests
{
    [Fact]
    public async Task Gives_memory_back_once_enough_was_allocated()
    {
        await using var lean = new LeanMemory(TimeSpan.FromMilliseconds(5));
        WeakReference garbage = Allocate((int)LeanMemory.Worth);

        for (int i = 0; i < 1000 && (garbage.IsAlive || lean.Collections == 0); i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.Multiple(
            () => garbage.IsAlive.ShouldBeFalse(),
            () => lean.Collections.ShouldBeGreaterThan(0));
    }

    [Fact]
    public async Task Stops_when_the_run_is_over()
    {
        var lean = new LeanMemory(TimeSpan.FromMilliseconds(5));
        await Should.NotThrowAsync(async () => await lean.DisposeAsync());
        int before = lean.Collections;
        Allocate((int)LeanMemory.Worth * 2);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        lean.Collections.ShouldBe(before);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Allocate(int bytes) => new(new byte[bytes]);
}

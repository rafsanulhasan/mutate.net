namespace MutateNet.Core.Tests;

/// <summary><see cref="OffContext"/>: code goes on without the caller's context.</summary>
public sealed class OffContextTests
{
    [Fact]
    public void Without_a_context_the_code_goes_on_at_once()
    {
        SynchronizationContext? before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            OffContext.Leave().GetAwaiter().IsCompleted.ShouldBeTrue();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }
    }

    [Fact]
    public async Task With_a_context_it_goes_on_in_the_pool_without_one()
    {
        var context = new SynchronizationContext();
        SynchronizationContext? seen = context;
        bool pool = false;

        async Task GoOnAsync()
        {
            await OffContext.Leave();
            (seen, pool) = (SynchronizationContext.Current, Thread.CurrentThread.IsThreadPoolThread);
        }

        SynchronizationContext? before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        Task run;
        try
        {
            OffContext.Leave().IsCompleted.ShouldBeFalse();
            run = GoOnAsync();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }

        await run;
        (seen, pool).ShouldBe((null, true));
    }

    [Theory]
    [InlineData(false, "mine")] // what flows with a call goes on with it
    [InlineData(true, null)]    // the compiler's code takes care of that itself
    public async Task What_comes_next_runs_in_the_pool(bool withoutFlow, string? expected)
    {
        var flows = new AsyncLocal<string?> { Value = "mine" };
        var next = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Next() => next.SetResult(flows.Value);

        if (withoutFlow)
        {
            OffContext.Leave().UnsafeOnCompleted(Next);
        }
        else
        {
            OffContext.Leave().OnCompleted(Next);
        }

        (await next.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken)).ShouldBe(expected);
    }
}

namespace MutateNet.Cli.Tests;

public sealed class StopSignalsTests
{
    private sealed class Clock : TimeProvider
    {
        public TimeSpan Now { get; set; } = TimeSpan.FromDays(1);

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }

    [Fact]
    public async Task The_first_request_cancels_the_run_and_a_later_one_ends_the_process()
    {
        var clock = new Clock();
        using var signals = new StopSignals(clock);
        var cancelled = new TaskCompletionSource();
        await using CancellationTokenRegistration registration = signals.Token.Register(cancelled.SetResult);
        signals.Token.IsCancellationRequested.ShouldBeFalse();

        signals.Request().ShouldBeTrue();
        await Should.NotThrowAsync(() => cancelled.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        // A terminal and the dotnet command both pass Ctrl+C on: that is one request.
        clock.Now += StopSignals.Together - TimeSpan.FromMilliseconds(1);
        signals.Request().ShouldBeTrue();
        clock.Now += TimeSpan.FromMilliseconds(1);
        signals.Request().ShouldBeFalse();
    }

    [Fact]
    public async Task What_a_stop_sets_off_does_not_run_in_the_signals_handler()
    {
        using var signals = new StopSignals(new Clock());
        var askedFirst = new TaskCompletionSource<bool>();
        using var asked = new ManualResetEventSlim();
        await using CancellationTokenRegistration registration = signals.Token.Register(() =>
        {
            // On the handler's thread this would wait in vain: Request() would not have returned yet.
            askedFirst.SetResult(asked.Wait(TimeSpan.FromSeconds(30)));
        });

        signals.Request();
        asked.Set();

        (await askedFirst.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken)).ShouldBeTrue();
    }

    [Fact]
    public void Listening_for_the_real_signals_can_start_and_end()
    {
        StopSignals? signals = null;

        Should.NotThrow(() => signals = new StopSignals());

        signals!.Token.IsCancellationRequested.ShouldBeFalse();
        Should.NotThrow(signals.Dispose);
    }
}

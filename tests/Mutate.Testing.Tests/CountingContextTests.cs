namespace MutateNet.Testing.Tests;

public sealed class CountingContextTests
{
    private readonly CountingContext _context = new();

    private static async Task<int> Away(Task<int> task) => await task.ConfigureAwait(false);

    private static async Task<int> Back(Task<int> task) => await task.ConfigureAwait(true);

    private static async Task<int> Plain(Task<int> task) => await task;

    [Theory]
    [InlineData("false", 0)]
    [InlineData("true", 1)]
    [InlineData("none", 1)]
    public async Task An_await_that_waits_is_counted_when_it_comes_back(string configured, int posts)
    {
        var source = new TaskCompletionSource<int>();

        Task<int> running = _context.Call(() => configured switch
        {
            "false" => Away(source.Task),
            "true" => Back(source.Task),
            _ => Plain(source.Task),
        });
        Assert.Equal(0, _context.Posts);
        source.SetResult(3);

        Assert.Equal(3, await running);
        Assert.Equal(posts, _context.Posts);
    }

    [Fact]
    public async Task An_await_of_a_task_that_is_done_sends_nothing_back()
    {
        Assert.Equal(3, await _context.Call(() => Back(Task.FromResult(3))));
        Assert.Equal(0, _context.Posts);
    }

    [Fact]
    public async Task Work_sent_back_runs_on_the_context_and_so_do_the_awaits_after_it()
    {
        var first = new TaskCompletionSource();
        var second = new TaskCompletionSource();
        var on = new List<bool>();
        async Task Twice()
        {
            await first.Task;
            on.Add(_context.IsCurrent);
            await second.Task;
            on.Add(_context.IsCurrent);
        }

        Task running = _context.Call(Twice);
        first.SetResult();
        second.SetResult();
        await running;

        Assert.Equal([true, true], on);
        Assert.InRange(_context.Posts, 1, 2);
    }

    [Fact]
    public void A_call_puts_the_callers_context_back_also_when_it_throws()
    {
        SynchronizationContext? before = SynchronizationContext.Current;
        bool on = false;

        _context.Call(() => { on = _context.IsCurrent; });
        Assert.True(on);
        Assert.Same(before, SynchronizationContext.Current);

        Assert.Equal("own", Assert.Throws<FormatException>(() => _context.Call(() => throw new FormatException("own"))).Message);
        Assert.Same(before, SynchronizationContext.Current);
        Assert.False(_context.IsCurrent);
    }

    [Fact]
    public void Work_that_is_sent_runs_at_once_on_the_context_and_is_not_counted()
    {
        (object? State, bool On) got = default;

        _context.Send(state => got = (state, _context.IsCurrent), "x");

        Assert.Equal(("x", true), got);
        Assert.Equal(0, _context.Posts);
    }

    [Fact]
    public async Task Posted_work_gets_its_state()
    {
        var got = new TaskCompletionSource<object?>();

        _context.Post(state => got.SetResult(state), "x");

        Assert.Equal("x", await got.Task);
    }

    [Fact]
    public void A_copy_is_the_context_itself() => Assert.Same(_context, _context.CreateCopy());

    [Fact]
    public void A_method_is_needed()
    {
        Assert.Equal("method", Assert.Throws<ArgumentNullException>(() => _context.Call(null!)).ParamName);
        Assert.Equal("method", Assert.Throws<ArgumentNullException>(() => _context.Call<int>(null!)).ParamName);
    }
}

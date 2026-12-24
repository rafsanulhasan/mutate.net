using System.Collections.Concurrent;
using System.Diagnostics;
using MutateNet.Runtime.Source;

namespace MutateNet.CSharp.Tests;

/// <summary>What the property.* mutants and the async.configure-await-* mutants run in place of the original call (src/Mutate.Runtime).</summary>
public sealed class RuntimeHelperTests
{
    [Fact]
    public void An_update_that_is_not_atomic_still_updates()
    {
        int i = int.MaxValue;
        long l = long.MaxValue;
        uint u = uint.MaxValue;
        ulong v = ulong.MaxValue;
        Assert.Equal((int.MinValue, long.MinValue, 0u, 0ul), (PropertyMutants.Increment(ref i), PropertyMutants.Increment(ref l), PropertyMutants.Increment(ref u), PropertyMutants.Increment(ref v)));
        Assert.Equal((int.MinValue, long.MinValue, 0u, 0ul), (i, l, u, v));
        Assert.Equal((int.MaxValue, long.MaxValue, uint.MaxValue, ulong.MaxValue), (PropertyMutants.Decrement(ref i), PropertyMutants.Decrement(ref l), PropertyMutants.Decrement(ref u), PropertyMutants.Decrement(ref v)));
        Assert.Equal((int.MaxValue, long.MaxValue, uint.MaxValue, ulong.MaxValue), (i, l, u, v));
        Assert.Equal(
            (int.MinValue + 2, long.MinValue + 2, 2u, 2ul),
            (PropertyMutants.Add(ref i, 3), PropertyMutants.Add(ref l, 3), PropertyMutants.Add(ref u, 3), PropertyMutants.Add(ref v, 3)));
        Assert.Equal((int.MinValue + 2, long.MinValue + 2, 2u, 2ul), (i, l, u, v));
    }

    [Fact]
    public void An_exchange_returns_the_old_value()
    {
        string text = "old";
        Assert.Equal("old", PropertyMutants.Exchange(ref text, "new"));
        Assert.Equal("new", text);

        int number = 1;
        Assert.Equal(1, PropertyMutants.CompareExchange(ref number, 5, 2));
        Assert.Equal(1, number);
        Assert.Equal(1, PropertyMutants.CompareExchange(ref number, 5, 1));
        Assert.Equal(5, number);

        // References are compared, not their contents.
        string same = new('a', 2), equal = new('a', 2), place = same;
        Assert.Same(same, PropertyMutants.CompareExchange(ref place, "b", equal));
        Assert.Same(same, place);
        Assert.Same(same, PropertyMutants.CompareExchange(ref place, "b", same));
        Assert.Equal("b", place);
    }

    [Fact]
    public void Dictionary_calls_do_what_the_atomic_ones_do()
    {
        var numbers = new ConcurrentDictionary<string, int>();
        int made = 0;

        Assert.Equal(1, PropertyMutants.GetOrAdd(numbers, "a", 1));
        Assert.Equal(1, PropertyMutants.GetOrAdd(numbers, "a", 2));
        Assert.Equal(11, PropertyMutants.GetOrAdd(numbers, "b", key => { made++; return key.Length + 10; }));
        Assert.Equal(11, PropertyMutants.GetOrAdd(numbers, "b", _ => { made++; return 0; }));
        Assert.Equal(1, made);
        Assert.Equal(7, PropertyMutants.AddOrUpdate(numbers, "c", 7, (_, old) => old * 2));
        Assert.Equal(14, PropertyMutants.AddOrUpdate(numbers, "c", 7, (_, old) => old * 2));
        Assert.Equal(1, PropertyMutants.AddOrUpdate(numbers, "d", key => key.Length, (key, old) => old + key.Length + 5));
        Assert.Equal(7, PropertyMutants.AddOrUpdate(numbers, "d", key => key.Length, (key, old) => old + key.Length + 5));
        Assert.True(PropertyMutants.TryAdd(numbers, "e", 9));
        Assert.False(PropertyMutants.TryAdd(numbers, "e", 10));

        Assert.Equal([("a", 1), ("b", 11), ("c", 14), ("d", 7), ("e", 9)], numbers.OrderBy(n => n.Key, StringComparer.Ordinal).Select(n => (n.Key, n.Value)));
    }

    [Fact]
    public void A_removed_lock_lets_one_thread_in_again_and_fails_the_next()
    {
        object gate = new();
        PropertyMutants.Unlocked outer = PropertyMutants.Unlock(gate);
        PropertyMutants.Unlocked inner = PropertyMutants.Unlock(gate);
        inner.Dispose();

        Assert.Equal("mutate.net: two threads are inside this section at once (its lock was removed), and it changes shared state.", FromAnotherThread()?.Message);
        outer.Dispose();
        Assert.Null(FromAnotherThread());
        PropertyMutants.Unlock(gate).Dispose();

        Exception? FromAnotherThread()
        {
            Exception? thrown = null;
            var thread = new Thread(() =>
            {
                try
                {
                    PropertyMutants.Unlock(gate).Dispose();
                }
                catch (InvalidOperationException exception)
                {
                    thrown = exception;
                }
            });
            thread.Start();
            thread.Join();
            return thrown;
        }
    }

    [Fact]
    public void A_slowed_body_takes_ten_times_as_long()
    {
        long start = Stopwatch.GetTimestamp();
        using (PropertyMutants.Slow(true))
        {
            using (PropertyMutants.Slow(true))
            {
                Thread.Sleep(20);
            }
        }

        // At least 20 ms and nine times that; the inner call adds nothing of its own.
        Assert.InRange(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 199, double.MaxValue);
    }

    /// <summary>A context that runs what is posted to it on one thread.</summary>
    private sealed class OneThread : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];

        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        public static T Run<T>(Func<OneThread, Task<T>> code)
        {
            var context = new OneThread();
            SynchronizationContext? before = Current;
            SetSynchronizationContext(context);
            try
            {
                Task<T> task = code(context);
                task.ContinueWith(_ => context._queue.CompleteAdding(), TaskScheduler.Default);
                foreach ((SendOrPostCallback callback, object? state) in context._queue.GetConsumingEnumerable())
                {
                    callback(state);
                }

                return task.GetAwaiter().GetResult();
            }
            finally
            {
                SetSynchronizationContext(before);
            }
        }
    }

    /// <summary>A task that ends as named: at once, or in a callback of the context, which runs after the caller has suspended.</summary>
    private static Task<int> Ending(string how, bool later)
    {
        var task = new TaskCompletionSource<int>();
        void End()
        {
            _ = how switch
            {
                "faulted" => task.TrySetException(new FormatException("bad")),
                "canceled" => task.TrySetCanceled(),
                _ => task.TrySetResult(5),
            };
        }

        if (later)
        {
            SynchronizationContext.Current!.Post(_ => End(), null);
        }
        else
        {
            End();
        }

        return task.Task;
    }

    [Theory]
    [InlineData("done", false)]
    [InlineData("done", true)]
    [InlineData("faulted", true)]
    [InlineData("canceled", true)]
    public void Off_the_context_the_code_goes_on_elsewhere_with_the_same_outcome(string how, bool later)
    {
        string plain = OneThread.Run(async context => await Outcome(context, async () => { await MutantAwait.ResumeOffCapturedContext((Task)Ending(how, later)); return 5; }).ConfigureAwait(false));
        string typed = OneThread.Run(async context => await Outcome(context, async () => await MutantAwait.ResumeOffCapturedContext(Ending(how, later))).ConfigureAwait(false));

        string expected = how switch { "faulted" => "FormatException off", "canceled" => "TaskCanceledException off", _ => "5 off" };
        Assert.Equal((expected, expected), (plain, typed));
    }

    [Fact]
    public async Task Without_a_context_or_a_scheduler_the_await_is_the_original_one()
    {
        await Task.Run(async () =>
        {
            var task = new TaskCompletionSource<int>();
            // The awaited task is x itself, not one that ends after it.
            Assert.False(MutantAwait.ResumeOffCapturedContext(task.Task).GetAwaiter().IsCompleted);
            task.SetResult(3);
            Assert.True(MutantAwait.ResumeOffCapturedContext(task.Task).GetAwaiter().IsCompleted);
            Assert.True(MutantAwait.ResumeOffCapturedContext((Task)task.Task).GetAwaiter().IsCompleted);
            Assert.Equal(3, await MutantAwait.ResumeOffCapturedContext(task.Task));

            // The base class posts to the thread pool: nothing is captured for it either.
            SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
            Assert.True(MutantAwait.ResumeOffCapturedContext(task.Task).GetAwaiter().IsCompleted);
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_scheduler_is_left_like_a_context()
    {
        var exclusive = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
        (bool Before, bool After) on = await Task.Factory.StartNew(
            async () =>
            {
                bool before = TaskScheduler.Current == exclusive;
                await MutantAwait.ResumeOffCapturedContext(Task.CompletedTask);
                return (before, TaskScheduler.Current == exclusive);
            },
            TestContext.Current.CancellationToken,
            TaskCreationOptions.None,
            exclusive).Unwrap();

        Assert.Equal((true, false), on);
    }

    [Theory]
    [InlineData("done", false)]
    [InlineData("done", true)]
    [InlineData("faulted", false)]
    [InlineData("faulted", true)]
    [InlineData("canceled", true)]
    public void On_the_context_the_code_goes_on_there_with_the_same_outcome(string how, bool later)
    {
        string plain = OneThread.Run(async context => await Plain(context, Ending(how, later)).ConfigureAwait(false));
        string typed = OneThread.Run(async context => await Typed(context, Ending(how, later)).ConfigureAwait(false));

        string expected = how switch { "faulted" => "bad on", "canceled" => "TaskCanceledException on", _ => "5 on" };
        Assert.Equal((expected, expected), (plain, typed));

        // Each awaits by itself: a method around the await would be back on the context anyway.
        static async Task<string> Plain(OneThread context, Task task)
        {
            string result = "5";
            try
            {
                await MutantAwait.ResumeOnCapturedContext(task);
            }
            catch (Exception exception)
            {
                result = exception is FormatException ? exception.Message : exception.GetType().Name;
            }

            return result + (SynchronizationContext.Current == context ? " on" : " off");
        }

        static async Task<string> Typed(OneThread context, Task<int> task)
        {
            string result;
            try
            {
                result = (await MutantAwait.ResumeOnCapturedContext(task)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception exception)
            {
                result = exception is FormatException ? exception.Message : exception.GetType().Name;
            }

            return result + (SynchronizationContext.Current == context ? " on" : " off");
        }
    }

    [Fact]
    public void A_context_that_is_blocked_holds_the_await_up_even_after_a_task_that_is_done()
    {
        var blocked = new Blocked();
        (bool plain, bool typed) = new MutateNet.Testing.CountingContext().Call(() =>
        {
            SynchronizationContext.SetSynchronizationContext(blocked);
            return (MutantAwait.ResumeOnCapturedContext(Task.CompletedTask).GetAwaiter().IsCompleted,
                MutantAwait.ResumeOnCapturedContext(Task.FromResult(1)).GetAwaiter().IsCompleted);
        });

        Assert.Equal((false, false, 2), (plain, typed, blocked.Held));
    }

    /// <summary>A context whose only thread is never free.</summary>
    private sealed class Blocked : SynchronizationContext
    {
        public int Held { get; private set; }

        public override void Post(SendOrPostCallback d, object? state) => Held++;
    }

    [Fact]
    public async Task Without_a_context_the_capture_mutant_awaits_the_task_itself()
    {
        await Task.Run(async () =>
        {
            Assert.True(MutantAwait.ResumeOnCapturedContext(Task.CompletedTask).GetAwaiter().IsCompleted);
            Assert.Equal(3, await MutantAwait.ResumeOnCapturedContext(Task.FromResult(3)));

            SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
            Assert.True(MutantAwait.ResumeOnCapturedContext(Task.FromResult(3)).GetAwaiter().IsCompleted);
        }, TestContext.Current.CancellationToken);
    }

    private static async Task<string> Outcome(OneThread context, Func<Task<int>> run)
    {
        // The inner method's own await is what leaves the context or not.
        async Task<string> Inner()
        {
            string result;
            try
            {
                result = (await run().ConfigureAwait(false)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception exception)
            {
                result = exception.GetType().Name;
            }

            return result + (SynchronizationContext.Current == context ? " on" : " off");
        }

        return await Inner().ConfigureAwait(false);
    }
}

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// How the property.parallel.* and property.performance.* mutants stretch time (src/Mutate.Runtime/PropertyMutants.cs), so
/// that threads which run together do meet. "At least" is asserted for every pass; "less than" only for one of as many
/// passes as fit in some seconds, because a busy machine may delay any single one.
/// </summary>
public sealed class RuntimeWindowTests : RuntimeCopy
{
    private const int ActiveHitsOffset = 20;

    private static readonly TimeSpan s_firstWindow = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan s_window = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 5000);

    private static TimeSpan Time(Action run)
    {
        long start = Stopwatch.GetTimestamp();
        run();
        return Stopwatch.GetElapsedTime(start);
    }

    private static TimeSpan Best(int passes, Action run) => Enumerable.Range(0, passes).Min(_ => Time(run));

    /// <summary>True as soon as one pass takes less than <paramref name="limit"/>.</summary>
    private static bool Once(TimeSpan limit, Action run)
    {
        long start = Stopwatch.GetTimestamp();
        do
        {
            if (Time(run) < limit)
            {
                return true;
            }

            // Few enough tries that the windows of a mutant of the runtime itself stay open.
            Thread.Sleep(20);
        }
        while (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(10));

        return false;
    }

    private static void Together(params Action[] runs)
    {
        using var barrier = new Barrier(runs.Length);
        Thread[] threads = [.. runs.Select(run => new Thread(() => { barrier.SignalAndWait(); run(); }))];
        Array.ForEach(threads, t => t.Start());
        Array.ForEach(threads, t => t.Join());
    }

    private delegate int Update(ref int location);

    private Update Increment => Type("PropertyMutants").GetMethod("Increment", [typeof(int).MakeByRefType()])!.CreateDelegate<Update>();

    private Func<object, IDisposable> Unlock
    {
        get
        {
            MethodInfo unlock = Type("PropertyMutants").GetMethod("Unlock")!;
            return gate =>
            {
                try
                {
                    return (IDisposable)unlock.Invoke(null, [gate])!;
                }
                catch (TargetInvocationException exception)
                {
                    throw exception.InnerException!;
                }
            };
        }
    }

    /// <summary>Attaches a page and returns what sets the hits of the active mutant on it.</summary>
    private Action<int> Hits()
    {
        using Mtp.ControlPage page = Attach(3);
        string path = page.Path;
        return hits => WriteInt(path, ActiveHitsOffset, hits);
    }

    [Fact]
    public void Every_update_waits_for_another_thread_between_its_read_and_its_write()
    {
        var dictionary = new ConcurrentDictionary<string, int>();
        Func<string, int> add = _ => 1;
        Func<string, int, int> update = (_, old) => old;
        (string Method, object?[] Arguments)[] calls =
        [
            ("Increment", [1]), ("Increment", [1L]), ("Increment", [1u]), ("Increment", [1ul]),
            ("Decrement", [1]), ("Decrement", [1L]), ("Decrement", [1u]), ("Decrement", [1ul]),
            ("Add", [1, 1]), ("Add", [1L, 1L]), ("Add", [1u, 1u]), ("Add", [1ul, 1ul]),
            ("Exchange", [1, 1]), ("CompareExchange", [1, 1, 1]),
            ("GetOrAdd", [dictionary, "a", 1]), ("AddOrUpdate", [dictionary, "a", add, update]), ("TryAdd", [dictionary, "a", 1]),
        ];

        foreach ((string name, object?[] arguments) in calls)
        {
            MethodInfo method = Type("PropertyMutants").GetMethods().Select(m => Close(m, name, arguments)).First(m => m is not null)!;
            TimeSpan time = Time(() => method.Invoke(null, arguments));
            Assert.True(time >= s_firstWindow, $"{method}: {time}");
        }

        // The overload that takes these arguments, with its type parameters filled in.
        static MethodInfo? Close(MethodInfo method, string name, object?[] arguments)
        {
            if (method.Name != name || method.GetParameters().Length != arguments.Length)
            {
                return null;
            }

            if (method.IsGenericMethodDefinition)
            {
                method = method.MakeGenericMethod(method.GetGenericArguments().Length == 1 ? [typeof(int)] : [typeof(string), typeof(int)]);
            }

            return method.GetParameters().Zip(arguments).All(p =>
            {
                Type type = p.First.ParameterType;
                return (type.IsByRef ? type.GetElementType()! : type).IsInstanceOfType(p.Second);
            })
                ? method
                : null;
        }
    }

    [Fact]
    public void Two_threads_that_run_together_lose_an_update()
    {
        Update increment = Increment;
        int lost = 0;
        for (int round = 0; round < 30 || (lost == 0 && round < 200); round++)
        {
            int number = 0;
            Together(() => increment(ref number), () => increment(ref number));
            Assert.InRange(number, 1, 2);
            lost += 2 - number;
        }

        Assert.True(lost > 0);

        // Everyone has left again: a thread alone waits as before.
        int alone = 0;
        Assert.True(Time(() => increment(ref alone)) >= s_firstWindow);
    }

    [Fact]
    public void The_window_gets_shorter_as_the_mutant_is_hit_more_often_and_then_closes()
    {
        Update increment = Increment;
        Func<object, IDisposable> unlock = Unlock;
        Action<int> hits = Hits();
        object gate = new();
        int number = 0;
        Action[] passes = [() => increment(ref number), () => unlock(gate).Dispose()];

        foreach (Action pass in passes)
        {
            hits(20);
            Assert.True(Time(pass) >= s_firstWindow);

            hits(21);
            pass();
            Assert.True(Best(100, pass) >= s_window);
            // SpinWait left to itself would sleep, for a millisecond at least.
            Assert.True(Once(TimeSpan.FromMilliseconds(15), () => { for (int i = 0; i < 20; i++) { pass(); } }));

            hits(2000);
            Assert.True(Best(20, pass) >= s_window);

            hits(2001);
            Assert.True(Once(s_window, pass));
        }
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(20, 50)]
    [InlineData(21, 5000)]
    [InlineData(2000, 5000)]
    [InlineData(2001, null)]
    public void The_window_after_so_many_hits_is_a_part_of_a_second(int hits, int? part) =>
        Type("PropertyMutants").GetMethod("WindowAfter", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [hits]).ShouldBe(part is { } p ? Stopwatch.Frequency / p : 0L);

    [Fact]
    public void Everyone_who_came_has_left()
    {
        Update increment = Increment;
        int number = 0;
        for (int round = 0; round < 30; round++)
        {
            Together(() => increment(ref number), () => increment(ref number), () => increment(ref number));
        }

        ((int[])Type("PropertyMutants").GetField("s_inside", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!).ShouldAllBe(inside => inside == 0);
    }

    private delegate T Update<T>(ref T location);

    private Update<T> Updates<T>(string method) where T : struct =>
        Type("PropertyMutants").GetMethod(method, [typeof(T).MakeByRefType()])!.CreateDelegate<Update<T>>();

    /// <summary>A test of something else that runs beside it must not close the window: the verdict would be chance again.</summary>
    [Fact]
    public void Threads_that_update_different_numbers_wait_as_if_alone()
    {
        TwoNumbers<int>();
        TwoNumbers<long>();
        TwoNumbers<uint>();
        TwoNumbers<ulong>();

        void TwoNumbers<T>() where T : struct
        {
            foreach (Update<T> update in (Update<T>[])[Updates<T>("Increment"), Updates<T>("Decrement")])
            {
                // Pinned, and next to each other: they never share a place.
                T[] numbers = GC.AllocateArray<T>(2, pinned: true);
                TimeSpan first = default, second = default;
                Together(() => first = Time(() => update(ref numbers[0])), () => second = Time(() => update(ref numbers[1])));
                Assert.Multiple(() => first.ShouldBeGreaterThanOrEqualTo(s_firstWindow), () => second.ShouldBeGreaterThanOrEqualTo(s_firstWindow));
            }
        }
    }

    private int PlaceOf(object shared) => (int)Type("PropertyMutants").GetMethod("PlaceOf", BindingFlags.Static | BindingFlags.NonPublic, [typeof(object)])!.Invoke(null, [shared])!;

    [Fact]
    public void Only_threads_that_use_the_same_dictionary_meet()
    {
        MethodInfo method = Type("PropertyMutants").GetMethods().Single(m => m.Name == "TryAdd").MakeGenericMethod(typeof(string), typeof(int));
        var add = method.CreateDelegate<Func<ConcurrentDictionary<string, int>, string, int, bool>>();
        var one = new ConcurrentDictionary<string, int>();
        var other = new ConcurrentDictionary<string, int>();
        while (PlaceOf(other) == PlaceOf(one))
        {
            other = new ConcurrentDictionary<string, int>();
        }

        TimeSpan first = default, second = default;
        Together(() => first = Time(() => add(one, "a", 1)), () => second = Time(() => add(other, "a", 1)));
        Assert.Multiple(() => first.ShouldBeGreaterThanOrEqualTo(s_firstWindow), () => second.ShouldBeGreaterThanOrEqualTo(s_firstWindow));

        // On the same one both find nothing, and both say that they added it.
        int both = 0;
        for (int round = 0; round < 200 && both == 0; round++)
        {
            var shared = new ConcurrentDictionary<string, int>();
            bool left = false, right = false;
            Together(() => left = add(shared, "a", 1), () => right = add(shared, "a", 2));
            both += left && right ? 1 : 0;
        }

        both.ShouldBe(1);
    }

    [Fact]
    public void Of_two_threads_in_a_section_without_its_lock_exactly_one_fails()
    {
        Func<object, IDisposable> unlock = Unlock;
        TimeSpan best = TimeSpan.MaxValue;
        for (int round = 0; round < 30 || (best >= s_firstWindow && round < 200); round++)
        {
            object gate = new();
            using var tried = new CountdownEvent(2);
            int failed = 0;
            void Enter()
            {
                IDisposable? inside = null;
                TimeSpan time = Time(() =>
                {
                    try
                    {
                        inside = unlock(gate);
                    }
                    catch (InvalidOperationException)
                    {
                        Interlocked.Increment(ref failed);
                    }
                });
                tried.Signal();
                tried.Wait();
                if (inside is not null)
                {
                    lock (tried)
                    {
                        best = time < best ? time : best;
                    }

                    inside.Dispose();
                }
            }

            Together(Enter, Enter);
            Assert.Equal(1, failed);

            // The next one on the same object is alone, and waits again.
            Assert.True(Time(() => unlock(gate).Dispose()) >= s_firstWindow);
        }

        // The first thread goes on as soon as the second one has come.
        Assert.True(best < s_firstWindow, $"{best}");
    }

    private IDisposable Slow(bool active) => (IDisposable)Type("PropertyMutants").GetMethod("Slow")!.Invoke(null, [active])!;

    [Fact]
    public void Only_the_outermost_active_call_slows_the_code_down()
    {
        void Body() => Thread.Sleep(5);
        void Run(bool active, Action body)
        {
            using (Slow(active))
            {
                body();
            }
        }

        Assert.True(Best(5, () => Run(true, Body)) >= TimeSpan.FromMilliseconds(50));
        Assert.True(Once(TimeSpan.FromMilliseconds(45), () => Run(false, Body)));
        // 50 ms; were the inner call slowed as well, 500 ms.
        Assert.True(Once(TimeSpan.FromMilliseconds(400), () => Run(true, () => Run(true, Body))));
    }

    [Fact]
    public void At_most_five_seconds_of_a_run_go_into_slowing_down()
    {
        Action<int> hits = Hits();
        hits(2);

        // What was slowed so far, in seconds: a body that started in the future takes some of it back.
        void Add(double seconds) => End(seconds).Dispose();
        IDisposable End(double seconds) =>
            (IDisposable)Activator.CreateInstance(Type("PropertyMutants+Slowed"), Stopwatch.GetTimestamp() - (long)(seconds / 9 * Stopwatch.Frequency))!;
        bool Slows() => Time(() => Add(0.1)) >= TimeSpan.FromMilliseconds(100);

        Assert.True(Slows());
        Assert.True(Time(() => Add(1000)) < TimeSpan.FromSeconds(500));
        Assert.True(Once(TimeSpan.FromMilliseconds(100), () => Add(0.1)));
        Together(() => Add(-600), () => Add(-600));
        Assert.True(Slows());
        Add(1000);
        Add(-798); // two seconds are left, more or less
        Assert.True(Slows());
        Add(1000);

        // The next run, with its first hit, starts from nothing.
        hits(1);
        Slow(true).Dispose();
        Assert.True(Slows());
        Add(1000);
        hits(2);
        Assert.True(Once(TimeSpan.FromMilliseconds(100), () => { Slow(true).Dispose(); Add(0.1); }));
    }
}

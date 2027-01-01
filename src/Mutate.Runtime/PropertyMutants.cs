// Mutate.CSharp embeds this file: it marks the copy it adds to a mutated assembly as generated and moves it to
// the namespace MutateNet.Runtime, so that this project can be mutated like any other.
#pragma warning disable
namespace MutateNet.Runtime.Source
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Runtime.CompilerServices;
    using System.Threading;

    /// <summary>
    /// What the property.parallel.* and property.performance.* mutants run. Taking synchronization away gives code
    /// that fails only when two threads meet in a window of nanoseconds, so the verdict would be chance. These helpers
    /// hold that window open until another thread arrives (or a moment passes), so tests that do run the code on
    /// several threads at once see the failure every time, and tests that do not never see it.
    /// </summary>
    [global::System.Diagnostics.DebuggerNonUserCode]
    [global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    [global::System.Runtime.CompilerServices.CompilerGenerated]
    internal static unsafe class PropertyMutants
    {
        /// <summary>The message of the failure when two threads are inside a section whose lock a mutant took away.</summary>
        public const string OverlapMessage =
            "mutate.net: two threads are inside this section at once (its lock was removed), and it changes shared state.";

        // How long a thread waits for another one: long enough for threads started together to meet. The first passes of
        // a run wait longer, for a test that has only a few and a machine so busy that the other thread gets no core yet.
        private static readonly long s_window = Stopwatch.Frequency / 5000; // 200 µs
        private static readonly long s_firstWindow = Stopwatch.Frequency / 50; // 20 ms
        private const int FirstWindowsPerRun = 20;

        // Later passes do not wait, so that a test that calls the code very often is not slowed into a timeout.
        private const int WindowsPerRun = 2000;

        /// <summary>How long, in ticks of the stopwatch, the active mutant waits after this many hits.</summary>
        internal static long WindowAfter(int hits)
        {
            return hits <= FirstWindowsPerRun ? s_firstWindow : hits <= WindowsPerRun ? s_window : 0;
        }

        /// <summary>Waits as long as the number is <paramref name="alone"/>, until the window closes.</summary>
        private static void WaitWhile(ref int number, int alone)
        {
            long end = Stopwatch.GetTimestamp() + WindowAfter(MutantControl.ActiveHits);
            while (Volatile.Read(ref number) == alone && Before(end))
            {
                // The other thread may need this one's core. A SpinWait sleeps for a millisecond at times: too long here.
                Thread.Yield();
            }
        }

        private static bool Before(long end)
        {
            return Stopwatch.GetTimestamp() < end;
        }

        // How many threads are between the read and the write of an update, by what they update: threads that change something else
        // must not close the window. Two things in one place only make a window shorter, and seldom.
        private static readonly int[] s_inside = new int[1024];

        private static int PlaceOf(long what)
        {
            return (int)(unchecked((ulong)what * 0x9E3779B97F4A7C15UL) >> 54);
        }

        // Where it is in memory. When the collector moves it in between, this pass has no company.
        private static int PlaceOf(ref int location) { fixed (int* at = &location) { return PlaceOf((long)at); } }

        private static int PlaceOf(ref long location) { fixed (long* at = &location) { return PlaceOf((long)at); } }

        private static int PlaceOf(ref uint location) { fixed (uint* at = &location) { return PlaceOf((long)at); } }

        private static int PlaceOf(ref ulong location) { fixed (ulong* at = &location) { return PlaceOf((long)at); } }

        private static int PlaceOf(object shared)
        {
            return PlaceOf((long)RuntimeHelpers.GetHashCode(shared));
        }

        private static readonly ConditionalWeakTable<object, Section> s_sections = new ConditionalWeakTable<object, Section>();

        /// <summary>Between the read and the write of an update that is no longer atomic.</summary>
        private static void Window(int place)
        {
            // Whoever arrives has read its value already, so once two are here, both write from what they read.
            Interlocked.Increment(ref s_inside[place]);
            WaitWhile(ref s_inside[place], 1);
            Interlocked.Decrement(ref s_inside[place]);
        }

        public static int Increment(ref int location) { int old = Volatile.Read(ref location); Window(PlaceOf(ref location)); return location = unchecked(old + 1); }

        public static long Increment(ref long location) { long old = Volatile.Read(ref location); Window(PlaceOf(ref location)); return location = unchecked(old + 1); }

        public static uint Increment(ref uint location) { uint old = Volatile.Read(ref location); Window(PlaceOf(ref location)); return location = unchecked(old + 1); }

        public static ulong Increment(ref ulong location) { ulong old = Volatile.Read(ref location); Window(PlaceOf(ref location)); return location = unchecked(old + 1); }

        public static int Decrement(ref int location) { int old = Volatile.Read(ref location); Window(PlaceOf(ref location)); return location = unchecked(old - 1); }

        public static long Decrement(ref long location) { long old = Volatile.Read(ref location); Window(PlaceOf(ref location)); return location = unchecked(old - 1); }

        public static uint Decrement(ref uint location) { uint old = Volatile.Read(ref location); Window(PlaceOf(ref location)); return location = unchecked(old - 1); }

        public static ulong Decrement(ref ulong location) { ulong old = Volatile.Read(ref location); Window(PlaceOf(ref location)); return location = unchecked(old - 1); }

        public static int Add(ref int location, int value) { int old = Volatile.Read(ref location); Window(PlaceOf(ref location)); return location = unchecked(old + value); }

        public static long Add(ref long location, long value) { long old = Volatile.Read(ref location); Window(PlaceOf(ref location)); return location = unchecked(old + value); }

        public static uint Add(ref uint location, uint value) { uint old = Volatile.Read(ref location); Window(PlaceOf(ref location)); return location = unchecked(old + value); }

        public static ulong Add(ref ulong location, ulong value) { ulong old = Volatile.Read(ref location); Window(PlaceOf(ref location)); return location = unchecked(old + value); }

        public static T Exchange<T>(ref T location, T value) { T old = location; Window(PlaceOf(typeof(T))); location = value; return old; }

        public static T CompareExchange<T>(ref T location, T value, T comparand)
        {
            T old = location;
            bool same = typeof(T).IsValueType ? EqualityComparer<T>.Default.Equals(old, comparand) : ReferenceEquals(old, comparand);
            Window(PlaceOf(typeof(T))); // no address of a T
            if (same)
            {
                location = value;
            }

            return old;
        }

        public static TValue GetOrAdd<TKey, TValue>(ConcurrentDictionary<TKey, TValue> dictionary, TKey key, TValue value)
        {
            return GetOrAdd(dictionary, key, delegate { return value; });
        }

        public static TValue GetOrAdd<TKey, TValue>(ConcurrentDictionary<TKey, TValue> dictionary, TKey key, Func<TKey, TValue> factory)
        {
            TValue found;
            if (dictionary.TryGetValue(key, out found))
            {
                return found;
            }

            Window(PlaceOf(dictionary));
            TValue made = factory(key);
            dictionary[key] = made;
            return made;
        }

        public static TValue AddOrUpdate<TKey, TValue>(ConcurrentDictionary<TKey, TValue> dictionary, TKey key, TValue value, Func<TKey, TValue, TValue> update)
        {
            return AddOrUpdate(dictionary, key, delegate { return value; }, update);
        }

        public static TValue AddOrUpdate<TKey, TValue>(ConcurrentDictionary<TKey, TValue> dictionary, TKey key, Func<TKey, TValue> add, Func<TKey, TValue, TValue> update)
        {
            TValue found;
            bool exists = dictionary.TryGetValue(key, out found);
            Window(PlaceOf(dictionary));
            TValue made = exists ? update(key, found) : add(key);
            dictionary[key] = made;
            return made;
        }

        public static bool TryAdd<TKey, TValue>(ConcurrentDictionary<TKey, TValue> dictionary, TKey key, TValue value)
        {
            bool exists = dictionary.ContainsKey(key);
            Window(PlaceOf(dictionary));
            if (exists)
            {
                return false;
            }

            dictionary[key] = value;
            return true;
        }

        /// <summary>
        /// Stands in for a removed lock: lets every thread in, waits a moment for a second one, and fails that one. What
        /// it would do to the shared state depends on instructions interleaving; that it could is what the lock prevents.
        /// </summary>
        public static Unlocked Unlock(object gate)
        {
            Section section = s_sections.GetValue(gate, delegate { return new Section(); });
            int me = Environment.CurrentManagedThreadId;
            int owner = Interlocked.CompareExchange(ref section.Owner, me, 0);
            if (owner == me)
            {
                section.Depth++;
                return new Unlocked(section);
            }

            if (owner != 0)
            {
                Volatile.Write(ref section.Met, 1);
                throw new InvalidOperationException(OverlapMessage);
            }

            Volatile.Write(ref section.Met, 0);
            WaitWhile(ref section.Met, 0);
            return new Unlocked(section);
        }

        internal sealed class Section
        {
            public int Owner;
            public int Depth;
            public int Met;
        }

        internal struct Unlocked : IDisposable
        {
            private readonly Section _section;

            public Unlocked(Section section) { _section = section; }

            public void Dispose()
            {
                if (_section.Depth > 0)
                {
                    _section.Depth--;
                }
                else
                {
                    Volatile.Write(ref _section.Owner, 0);
                }
            }
        }

        [ThreadStatic]
        private static int t_slowDepth;

        private static long s_slowed;

        /// <summary>Makes the code until Dispose take ten times as long (the outermost call only, five seconds a run at most).</summary>
        public static Slowed Slow(bool active)
        {
            if (!active)
            {
                return new Slowed(0);
            }

            if (MutantControl.ActiveHits <= 1)
            {
                Volatile.Write(ref s_slowed, 0);
            }

            t_slowDepth++;
            return new Slowed(Stopwatch.GetTimestamp());
        }

        internal struct Slowed : IDisposable
        {
            private readonly long _start; // 0: not slowed

            public Slowed(long start) { _start = start; }

            public void Dispose()
            {
                if (_start == 0 || --t_slowDepth > 0)
                {
                    return;
                }

                long now = Stopwatch.GetTimestamp();
                long extra = (now - _start) * 9;
                long budgetsUsed = Interlocked.Add(ref s_slowed, extra) / (Stopwatch.Frequency * 5);
                if (Math.Max(0, budgetsUsed) == 0)
                {
                    while (Before(now + extra))
                    {
                    }
                }
            }
        }
    }
}

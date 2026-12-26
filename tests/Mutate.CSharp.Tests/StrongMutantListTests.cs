using MutateNet.CSharp.Mutators.Strong;

namespace MutateNet.CSharp.Tests;

/// <summary>What the opt-in mutators of the strong and all profiles make of every form they handle, and of the forms they leave alone.</summary>
public sealed class StrongMutantListTests
{
    [Fact]
    public void Numbers() => MutantList.Check(
        """
        public enum Mode { A, B }
        public static class C
        {
            public static object[] M(int a, Mode mode, byte b)
            {
                byte small = 5;
                b = 6;
                bool zero = mode == 0;
                long wide = 7;
                double promoted = 8;
                object boxed = 10;
                int[] ints = [0, 1, 2147483647, -11, -2147483648, 0x0F];
                uint[] uints = [0U, 12U, 4294967295U];
                long[] longs = [0L, 13L, 9223372036854775807L, -14L, -9223372036854775808];
                ulong[] ulongs = [0UL, 15UL, 18446744073709551615UL];
                float[] floats = [0F, 1.5F, 3.4028235E+38F];
                double[] doubles = [0.0, 2.5, 1E300];
                decimal[] decimals = [0M, 3.25M, 79228162514264337593543950335M];
                long negated = -16U;
                switch (a) { case 1: goto case 2; case 2: break; }
                return [small, b, zero, wide, promoted, boxed, ints, uints, longs, ulongs, floats, doubles, decimals, negated];
            }
        }
        """,
        ["constant."],
        ["constant.*"],
        """
        constant.to-zero: 7 => 0
        constant.increment: 7 => 8
        constant.negate: 7 => -7
        constant.to-zero: 8 => 0
        constant.increment: 8 => 9
        constant.negate: 8 => -8
        constant.zero-to-one: 0 => 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        constant.to-zero: 2147483647 => 0
        constant.negate: 2147483647 => -2147483647
        constant.to-zero: 11 => 0
        constant.increment: 11 => 12
        constant.to-zero: 0x0F => 0
        constant.increment: 0x0F => 16
        constant.negate: 0x0F => -0x0F
        constant.zero-to-one: 0U => 1U
        constant.to-zero: 12U => 0U
        constant.increment: 12U => 13U
        constant.to-zero: 4294967295U => 0U
        constant.zero-to-one: 0L => 1L
        constant.to-zero: 13L => 0L
        constant.increment: 13L => 14L
        constant.negate: 13L => -13L
        constant.to-zero: 9223372036854775807L => 0L
        constant.negate: 9223372036854775807L => -9223372036854775807L
        constant.to-zero: 14L => 0L
        constant.increment: 14L => 15L
        constant.zero-to-one: 0UL => 1UL
        constant.to-zero: 15UL => 0UL
        constant.increment: 15UL => 16UL
        constant.to-zero: 18446744073709551615UL => 0UL
        constant.zero-to-one: 0F => 1F
        constant.to-zero: 1.5F => 0F
        constant.increment: 1.5F => 2.5F
        constant.negate: 1.5F => -1.5F
        constant.to-zero: 3.4028235E+38F => 0F
        constant.negate: 3.4028235E+38F => -3.4028235E+38F
        constant.zero-to-one: 0.0 => 1D
        constant.to-zero: 2.5 => 0D
        constant.increment: 2.5 => 3.5D
        constant.negate: 2.5 => -2.5
        constant.to-zero: 1E300 => 0D
        constant.negate: 1E300 => -1E300
        constant.zero-to-one: 0M => 1M
        constant.to-zero: 3.25M => 0M
        constant.increment: 3.25M => 4.25M
        constant.negate: 3.25M => -3.25M
        constant.to-zero: 79228162514264337593543950335M => 0M
        constant.negate: 79228162514264337593543950335M => -79228162514264337593543950335M
        """);

    [Fact]
    public void Cultures_and_format_providers() => MutantList.Check(
        """
        using System;
        using System.Globalization;
        public static class Mine { public static int InvariantCulture => 1; public static string Only(IFormatProvider p) => ""; public static string Params(string s, params IFormatProvider[] p) => ""; public static string Other(int a, IFormatProvider p) => ""; public static int Other(int a) => a; public static string Named(int a = 1, IFormatProvider? p = null) => ""; }
        public static class Setter { public static string Name => nameof(CultureInfo.InvariantCulture); public static void Set(CultureInfo c) { CultureInfo.CurrentCulture = c; } }
        public class Instance { public CultureInfo CurrentCulture => CultureInfo.GetCultureInfo("en"); }
        public static class C
        {
            public static object[] M(double x, CultureInfo c, NumberFormatInfo n, Instance i, double? maybe, string s) =>
            [
                CultureInfo.InvariantCulture, CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture, CultureInfo.InstalledUICulture,
                NumberFormatInfo.InvariantInfo, NumberFormatInfo.CurrentInfo, DateTimeFormatInfo.InvariantInfo, DateTimeFormatInfo.CurrentInfo,
                Mine.InvariantCulture, i.CurrentCulture, x.ToString(c), x.ToString("N2", n), x.ToString("N2"), x.ToString(), x.ToString(provider: c, format: "F1"),
                Mine.Only(c), string.Format(c, "{0}", 1), maybe?.ToString(c) ?? "", s.ToUpper(c), Mine.Params("a", c), double.Parse(s, c), Convert.ToInt32(s, c), Mine.Other(1, c), Mine.Params("a", c, c), Mine.Named(a: 1, c),
                string.Format(c, "{0}", s?.Length), maybe?.ToString("N1", c)!,
            ];
        }
        """,
        ["culture."],
        ["culture.*"],
        """
        culture.invariant-to-current: CultureInfo.InvariantCulture => CultureInfo.CurrentCulture
        culture.current-to-invariant: CultureInfo.CurrentCulture => CultureInfo.InvariantCulture
        culture.current-to-invariant: CultureInfo.CurrentUICulture => CultureInfo.InvariantCulture
        culture.invariant-to-current: NumberFormatInfo.InvariantInfo => NumberFormatInfo.CurrentInfo
        culture.current-to-invariant: NumberFormatInfo.CurrentInfo => NumberFormatInfo.InvariantInfo
        culture.invariant-to-current: DateTimeFormatInfo.InvariantInfo => DateTimeFormatInfo.CurrentInfo
        culture.current-to-invariant: DateTimeFormatInfo.CurrentInfo => DateTimeFormatInfo.InvariantInfo
        culture.remove-provider: x.ToString(c) => x.ToString()
        culture.remove-provider: x.ToString("N2", n) => x.ToString("N2")
        culture.remove-provider: x.ToString(provider: c, format: "F1") => x.ToString(format: "F1")
        culture.remove-provider: string.Format(c, "{0}", 1) => string.Format("{0}", 1)
        culture.remove-provider: s.ToUpper(c) => s.ToUpper()
        culture.remove-provider: double.Parse(s, c) => double.Parse(s)
        culture.remove-provider: Convert.ToInt32(s, c) => Convert.ToInt32(s)
        culture.remove-provider: Mine.Named(a: 1, c) => Mine.Named(a: 1)
        culture.remove-provider: string.Format(c, "{0}", s?.Length) => string.Format("{0}", s?.Length)
        """);

    [Fact]
    public void Date_and_time_arithmetic() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        public static class C
        {
            public static object[] M(DateTime d, DateTimeOffset o, DateOnly day, TimeOnly t, TimeSpan s, int n, HashSet<TimeSpan> set) =>
            [
                d.AddYears(1), d.AddMonths(1), d.AddDays(-n), d.AddHours(n + 1), d.AddMinutes(value: 1), d.AddSeconds(1), d.AddMilliseconds(1), d.AddMicroseconds(1), d.AddTicks(1),
                d.Add(s), d.Subtract(s), d.Subtract(d), o.AddDays(2), o.Add(s), day.AddDays(3), t.AddHours(4), t.AddHours(4, out int wrapped), t.Add(s), s.Add(s), s.Subtract(s),
                set.Add(s), d.ToLocalTime(), d.IsDaylightSavingTime(), DateTime.DaysInMonth(1, 2),
            ];
        }
        """,
        ["time."],
        ["time.*"],
        """
        time.add-negate: d.AddYears(1) => d.AddYears(-(1))
        time.add-negate: d.AddMonths(1) => d.AddMonths(-(1))
        time.add-negate: d.AddDays(-n) => d.AddDays(n)
        time.add-negate: d.AddHours(n + 1) => d.AddHours(-(n + 1))
        time.add-negate: d.AddMinutes(value: 1) => d.AddMinutes(value: -(1))
        time.add-negate: d.AddSeconds(1) => d.AddSeconds(-(1))
        time.add-negate: d.AddMilliseconds(1) => d.AddMilliseconds(-(1))
        time.add-negate: d.AddMicroseconds(1) => d.AddMicroseconds(-(1))
        time.add-negate: d.AddTicks(1) => d.AddTicks(-(1))
        time.add-to-subtract: d.Add(s) => d.Subtract(s)
        time.subtract-to-add: d.Subtract(s) => d.Add(s)
        time.add-negate: o.AddDays(2) => o.AddDays(-(2))
        time.add-to-subtract: o.Add(s) => o.Subtract(s)
        time.add-negate: day.AddDays(3) => day.AddDays(-(3))
        time.add-negate: t.AddHours(4) => t.AddHours(-(4))
        time.add-to-subtract: s.Add(s) => s.Subtract(s)
        time.subtract-to-add: s.Subtract(s) => s.Add(s)
        """);

    [Fact]
    public void Thrown_exceptions() => MutantList.Check(
        """
        using System;
        using System.IO;
        public class Mine(int n) : IOException { public int N => n; }
        public static class Fake { public class Exception : System.Exception { } }
        public static class C
        {
            public static void M(int a, string s)
            {
                if (a == 1) throw new ArgumentException("one", nameof(a));
                if (a == 2) throw new ArgumentException();
                if (a == 3) throw new Exception("three");
                if (a == 4) throw new Mine(4);
                if (a == 5) throw new Mine(4) { Source = "five" };
                if (a == 6) throw new ArgumentException(message: "six");
                if (a == 7) throw new Fake.Exception();
                Exception kept = new IOException("kept");
                string t = s ?? throw new IOException("eight");
                if (a == 9) throw new FileNotFoundException(s + "nine");
                if (a == 10) throw kept;
            }
        }
        """,
        ["exception."],
        ["exception.*"],
        """
        exception.to-base: new ArgumentException("one", nameof(a)) => new global::System.Exception("one")
        exception.to-base: new ArgumentException() => new global::System.Exception()
        exception.to-base: new Mine(4) => new global::System.Exception()
        exception.to-base: new Mine(4) { Source = "five" } => new global::System.Exception()
        exception.to-base: new ArgumentException(message: "six") => new global::System.Exception()
        exception.to-base: new Fake.Exception() => new global::System.Exception()
        exception.to-base: new IOException("eight") => new global::System.Exception("eight")
        exception.to-base: new FileNotFoundException(s + "nine") => new global::System.Exception(s + "nine")
        """);

    [Fact]
    public void Optional_arguments() => MutantList.Check(
        """
        using System;
        using System.Runtime.CompilerServices;
        using System.Threading;
        public class Made { public Made(int a, int b = 2) { } public Made(int a) { } }
        public class Other { public Other(int a = 1, string? s = null) { } }
        public static class C
        {
            private static int F(int a, int b = 2, long c = 3, string s = "x", CancellationToken t = default, decimal m = 1m) => a;
            private static int G(int a, params int[] rest) => a;
            private static int H([CallerMemberName] string name = "", [CallerLineNumber] int line = 0) => line;
            private static int I(int a, IFormatProvider? p = null) => a;
            private static int J(int a = 1, in int b = 2) => a;
            private static int K(string? s = null, bool f = true, char c = 'c', double d = 1.5) => 1;
            private static T L<T>(T a, T? b = default) => a;
            private static int O(int a) => 1;
            private static T Q<T>(T a, T b = default!) => a;
            private static int R(int a = 97, params int[] rest) => a;
            private static int S(int a, int b = 2) => a;
            private static int O(int a, int b = 1) => 2;

            public static object[] M(int n, IFormatProvider p, CancellationToken token, Func<int, int> f, int[] xs, string? s) =>
            [
                F(1), F(1, 5), F(1, 2), F(1, 5, 6), F(1, 2, 3), F(1, c: 7, b: 8), F(1, b: 2, c: 3), F(1, s: "y"), F(1, s: "x"), F(1, t: token), F(1, t: default), F(1, t: default(CancellationToken)), F(1, m: 2), F(1, m: 1),
                G(1, 2), G(1, xs), H("a"), H("a", 1), I(1, p), J(n), J(1), J(1, in n), J(1, n), K("a"), K(null), K(s), K(f: false), K(f: true), K(c: 'd'), K(c: 'c'), K(d: 1.5), K(d: 2), K(d: 1e300),
                L(1, 2), Q(1, 2L), Q(1, 2), R('a'), R('b'), R(1, 2, 3), S(a: 1, 5), O(1, 5), f(1), new Made(1, 5), new Other(5), new Other(1), new Other(1, "z"), new Other(s: "z"), new Other { }, s?.IndexOf('a', 1) ?? 0, new Other(5, "w"), K(s?.Trim()),
            ];
        }
        """,
        ["argument."],
        ["argument.*"],
        """
        argument.remove-optional: F(1, 5) => F(1)
        argument.remove-optional: F(1, 5, 6) => F(1, 5)
        argument.remove-optional: F(1, c: 7, b: 8) => F(1, b: 8)
        argument.remove-optional: F(1, c: 7, b: 8) => F(1, c: 7)
        argument.remove-optional: F(1, s: "y") => F(1)
        argument.remove-optional: F(1, t: token) => F(1)
        argument.remove-optional: F(1, m: 2) => F(1)
        argument.remove-optional: J(n) => J()
        argument.remove-optional: J(1, n) => J(1)
        argument.remove-optional: K("a") => K()
        argument.remove-optional: K(s) => K()
        argument.remove-optional: K(f: false) => K()
        argument.remove-optional: K(c: 'd') => K()
        argument.remove-optional: K(d: 2) => K()
        argument.remove-optional: K(d: 1e300) => K()
        argument.remove-optional: L(1, 2) => L(1)
        argument.remove-optional: Q(1, 2) => Q(1)
        argument.remove-optional: R('a') => R()
        argument.remove-optional: R('b') => R()
        argument.remove-optional: new Other(5) => new Other()
        argument.remove-optional: new Other(1, "z") => new Other(1)
        argument.remove-optional: new Other(s: "z") => new Other()
        argument.remove-optional: new Other(5, "w") => new Other(5)
        argument.remove-optional: K(s?.Trim()) => K()
        """);

    [Fact]
    public void Returned_values() => MutantList.Check(
        """
        using System;
        using System.Collections;
        using System.Collections.Concurrent;
        using System.Collections.Generic;
        using System.Collections.Immutable;
        using System.Collections.ObjectModel;
        using System.Linq;
        using System.Threading.Tasks;
        namespace System.Collections.ObjectModel { public class Disposed<T> : IDisposable { public void Dispose() { } } }
        public abstract class Bag<T> : List<T>;
        file sealed class Hidden { public Hidden? Next => null; public Hidden? Self(Hidden? h) => h; }
        public class C<TItem>(string s, List<int> list, string[] xs, TItem item, C<TItem>? next, dynamic dyn)
        {
            private int _n;
            public string Text() => s + "x";
            public string? NullableText(string? t) => t;
            public string Field => s;
            public string this[int i] => xs[i];
            public string Get { get => s; set => _n = value.Length; }
            public string GetBlock { get { return s; } }
            public int Number() { return _n; }
            public bool Flag() => _n > 1;
            public DateTime Time() => DateTime.Now;
            public int? Maybe(int? a) => a;
            public string[] Array() => xs;
            public int[,] Grid(int[,] g) => g;
            public IEnumerable<int> Sequence() => list.Where(x => { return x > 1; });
            public IReadOnlyList<int> ReadOnly(IReadOnlyList<int> a) => a;
            public IReadOnlyCollection<int> ReadOnlyCollection(IReadOnlyCollection<int> a) => a;
            public ICollection<string?> Collection(ICollection<string?> a) => a;
            public IList<int> List(IList<int> a) => a;
            public IDictionary<string, int> Map(IDictionary<string, int> a) => a;
            public List<int> Concrete() => list;
            public List<int>? Nullable(List<int>? a) => a;
            public Dictionary<string, List<int>> Dictionary(Dictionary<string, List<int>> a) => a;
            public ConcurrentQueue<int> Queue(ConcurrentQueue<int> a) => a;
            public Collection<int> Objects(Collection<int> a) => a;
            public ReadOnlyCollection<int> NoConstructor(ReadOnlyCollection<int> a) => a;
            public ImmutableArray<int> Immutable(ImmutableArray<int> a) => a;
            public PriorityQueue<int, int> NotEnumerable(PriorityQueue<int, int> a) => a;
            public System.Collections.ObjectModel.Disposed<int> NotEnumerableEither(System.Collections.ObjectModel.Disposed<int> a) => a;
            public Bag<int> Abstract(Bag<int> a) => a;
            public Comparer<int> NotACollection(Comparer<int> a) => a;
            public ArrayList NotGeneric(ArrayList a) => a;
            public C<TItem>? Annotated() => next;
            public C<TItem> NotNull(C<TItem> a) => a;
            public TItem Generic() => item;
            public (int A, string B) Tuple() => (_n, s);
            public object Anonymous() => new { A = 1 };
            public object AnonymousArray() => new[] { new { A = 1 } };
            public object AnonymousTuple() => (new { A = 1 }, 2);
            public object AnonymousList() => System.Linq.Enumerable.ToList(new[] { new { A = 1 } });
            public object Boxed(object o) => o;
            public dynamic Dynamic() => dyn;
            public unsafe int* Pointer(int* p) => p;
            public unsafe int*[] Pointers(int*[] p) => p;
            public ref int ByRef() => ref _n;
            public ref readonly int ByRefReadonly() => ref _n;
            public int Literal() => 5;
            public int Default() => default(int);
            public int Throwing() => throw new Exception();
            public int[] Expression() => [1];
            public string EmptyString() => string.Empty;
            public int[] EmptyArray() => System.Array.Empty<int>();
            public List<int> New() => new List<int>();
            public List<int> NewWithoutArguments() => new List<int> { };
            public List<int> NewWithItems() => new List<int>() { 1 };
            public List<int> NewWithArguments() => new(list);
            public int Assigned() => _n = 4;
            public bool Out(out int r) => int.TryParse(s, out r);
            public Func<int> OutInLambda() => () => _n = 3;
            public void Void() => _n = 6;
            public async Task Plain() => await Task.Yield();
            public async Task<int> Async() => await Task.FromResult(_n + 7);
            public async Task<string> AsyncBlock() { await Task.Yield(); return s; }
            public static bool operator !(C<TItem> c) => c.Flag();
            public static explicit operator int(C<TItem> c) => c.Number();
            public C(string a) : this(1) => Text();
            public C(int a) : this("", [], [], default!, null, 1) => _n = a;
            public int Nested()
            {
                return Local(1) + Block();
                int Local(int a) => a;
                int Block() { return _n; }
            }
        }
        """,
        ["return."],
        ["return.*"],
        """
        return.default: h => default(global::Hidden? )
        return.empty-string: s + "x" => ""
        return.empty-string: t => ""
        return.empty-string: s => ""
        return.empty-string: xs[i] => ""
        return.empty-string: s => ""
        return.empty-string: s => ""
        return.default: _n => default(int)
        return.default: _n > 1 => default(bool)
        return.default: DateTime.Now => default(global::System.DateTime)
        return.default: a => default(int? )
        return.empty-collection: xs => global::System.Array.Empty<string>()
        return.empty-collection: list.Where(x => { return x > 1; }) => (global::System.Collections.Generic.IEnumerable<int>)global::System.Array.Empty<int>()
        return.empty-collection: a => (global::System.Collections.Generic.IReadOnlyList<int>)global::System.Array.Empty<int>()
        return.empty-collection: a => (global::System.Collections.Generic.IReadOnlyCollection<int>)global::System.Array.Empty<int>()
        return.empty-collection: a => (global::System.Collections.Generic.ICollection<string?>)global::System.Array.Empty<string?>()
        return.empty-collection: a => (global::System.Collections.Generic.IList<int>)global::System.Array.Empty<int>()
        return.empty-collection: list => new global::System.Collections.Generic.List<int>()
        return.empty-collection: a => new global::System.Collections.Generic.List<int>()
        return.empty-collection: a => new global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.List<int>>()
        return.empty-collection: a => new global::System.Collections.Concurrent.ConcurrentQueue<int>()
        return.empty-collection: a => new global::System.Collections.ObjectModel.Collection<int>()
        return.default: a => default(global::System.Collections.Immutable.ImmutableArray<int>)
        return.default: next => default(global::C<TItem>? )
        return.default: item => default(TItem? )
        return.default: (_n, s) => default((int _n, string s))
        return.default: p => default(int*)
        return.empty-collection: new List<int> { } => new global::System.Collections.Generic.List<int>()
        return.empty-collection: new List<int>() { 1 } => new global::System.Collections.Generic.List<int>()
        return.empty-collection: new(list) => new global::System.Collections.Generic.List<int>()
        return.default: await Task.FromResult(_n + 7) => default(int)
        return.empty-string: s => ""
        return.default: c.Flag() => default(bool)
        return.default: c.Number() => default(int)
        return.default: Local(1) + Block() => default(int)
        return.default: a => default(int)
        return.default: _n => default(int)
        """);

    [Fact]
    public void String_comparisons() => MutantList.Check(
        """
        using System;
        public enum Mine { Ordinal, OrdinalIgnoreCase }
        public class Holder { public StringComparer Ordinal => StringComparer.Ordinal; }
        public static class C
        {
            public static object[] M(Holder h) =>
            [
                StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase, StringComparison.CurrentCulture, StringComparison.CurrentCultureIgnoreCase,
                StringComparison.InvariantCulture, StringComparison.InvariantCultureIgnoreCase,
                StringComparer.Ordinal, StringComparer.OrdinalIgnoreCase, StringComparer.CurrentCulture, StringComparer.CurrentCultureIgnoreCase,
                StringComparer.InvariantCulture, StringComparer.InvariantCultureIgnoreCase, Mine.Ordinal, h.Ordinal,
            ];
        }
        """,
        ["comparison."],
        ["comparison.*"],
        """
        comparison.ignore-case: StringComparer.Ordinal => StringComparer.OrdinalIgnoreCase
        comparison.ignore-case: StringComparison.Ordinal => StringComparison.OrdinalIgnoreCase
        comparison.match-case: StringComparison.OrdinalIgnoreCase => StringComparison.Ordinal
        comparison.ignore-case: StringComparison.CurrentCulture => StringComparison.CurrentCultureIgnoreCase
        comparison.culture-swap: StringComparison.CurrentCulture => StringComparison.InvariantCulture
        comparison.match-case: StringComparison.CurrentCultureIgnoreCase => StringComparison.CurrentCulture
        comparison.culture-swap: StringComparison.CurrentCultureIgnoreCase => StringComparison.InvariantCultureIgnoreCase
        comparison.ignore-case: StringComparison.InvariantCulture => StringComparison.InvariantCultureIgnoreCase
        comparison.culture-swap: StringComparison.InvariantCulture => StringComparison.CurrentCulture
        comparison.match-case: StringComparison.InvariantCultureIgnoreCase => StringComparison.InvariantCulture
        comparison.culture-swap: StringComparison.InvariantCultureIgnoreCase => StringComparison.CurrentCultureIgnoreCase
        comparison.ignore-case: StringComparer.Ordinal => StringComparer.OrdinalIgnoreCase
        comparison.match-case: StringComparer.OrdinalIgnoreCase => StringComparer.Ordinal
        comparison.ignore-case: StringComparer.CurrentCulture => StringComparer.CurrentCultureIgnoreCase
        comparison.culture-swap: StringComparer.CurrentCulture => StringComparer.InvariantCulture
        comparison.match-case: StringComparer.CurrentCultureIgnoreCase => StringComparer.CurrentCulture
        comparison.culture-swap: StringComparer.CurrentCultureIgnoreCase => StringComparer.InvariantCultureIgnoreCase
        comparison.ignore-case: StringComparer.InvariantCulture => StringComparer.InvariantCultureIgnoreCase
        comparison.culture-swap: StringComparer.InvariantCulture => StringComparer.CurrentCulture
        comparison.match-case: StringComparer.InvariantCultureIgnoreCase => StringComparer.InvariantCulture
        comparison.culture-swap: StringComparer.InvariantCultureIgnoreCase => StringComparer.CurrentCultureIgnoreCase
        """);

    [Fact]
    public void Switch_arms_and_sections() => MutantList.Check(
        """
        using System;
        public static class C
        {
            public static int Arms(int a) => a switch { 1 => 10, 2 or 3 => 20, _ => 30 };
            public static int OnlyArm(int a) => a switch { _ => 1 };
            public static int OnlyPattern(int a) => a switch { int n => n };
            public static int NoDiscard(int a) => a switch { 1 => 10, int n => n };
            public static void Sections(int a)
            {
                switch (a) { case 1: Console.Write(1); break; case 2: case 3: Console.Write(2); break; default: Console.Write(3); break; }
                switch (a) { case 4: Console.Write(4); break; }
                switch (a) { case 5: int local = 1; break; case 6: local = 2; break; }
                switch (a) { case 5: Local(); break; case 6: void Local() { } break; }
                switch (a) { case 7: goto case 8; case 8: break; }
                switch (a) { case 9: goto default; default: break; }
                switch (a) { case 10: again: break; case 11: break; }
                switch (a) { case 12: case int when a > 3: break; case 13: default: break; case 14: break; }
            }
        }
        """,
        ["switch."],
        ["switch.*"],
        """
        switch.remove-arm: a switch { 1 => 10, 2 or 3 => 20, _ => 30 } => a switch { 2 or 3 => 20, _ => 30 }
        switch.remove-arm: a switch { 1 => 10, 2 or 3 => 20, _ => 30 } => a switch { 1 => 10, _ => 30 }
        switch.remove-arm: a switch { 1 => 10, int n => n } => a switch { int n => n }
        switch.remove-arm: a switch { 1 => 10, int n => n } => a switch { 1 => 10 }
        switch.remove-section: switch (a) { case 1: Console.Write(1); break; case 2: case 3: Console.Write(2); break; default: Console.Write(3); break; } => switch (a) { case 2: case 3: Console.Write(2); break; default: Console.Write(3); break; }
        switch.remove-section: switch (a) { case 1: Console.Write(1); break; case 2: case 3: Console.Write(2); break; default: Console.Write(3); break; } => switch (a) { case 1: Console.Write(1); break; default: Console.Write(3); break; }
        switch.remove-section: switch (a) { case 12: case int when a > 3: break; case 13: default: break; case 14: break; } => switch (a) { case 13: default: break; case 14: break; }
        switch.remove-section: switch (a) { case 12: case int when a > 3: break; case 13: default: break; case 14: break; } => switch (a) { case 12: case int when a > 3: break; case 13: default: break; }
        """);

    [Fact]
    public void With_expressions() => MutantList.Check(
        """
        public record P(int X, int Y);
        public static class C
        {
            public static P Move(P p) => p with { X = 1 };
            public static P Copy(P p) => p with { };
            public static P Both(P p) => (p with { X = 1 }) with { Y = 2 };
        }
        """,
        ["with."],
        ["with.*"],
        """
        with.remove: p with { X = 1 } => p
        with.remove: (p with { X = 1 }) with { Y = 2 } => (p with { X = 1 } )
        with.remove: p with { X = 1 } => p
        """);

    [Fact]
    public void Every_other_relational_operator() => MutantList.Check(
        """
        public static class C
        {
            public static bool[] M(int a, int b, string s, string? t, bool f, int? n) =>
                [a < b, a <= b, a > b, a >= b, a == b, a != b, s == t, t == null, null != t, t == default, f == true, n == null, null == n, n == default, n == 1];
        }
        """,
        ["rel.", "eq."],
        ["rel.*", "eq.*"],
        """
        rel.lt-to-le: a < b => a <= b
        rel.lt-to-ge: a < b => a >= b
        rel.lt-to-gt: a < b => a > b
        rel.lt-to-eq: a < b => a == b
        rel.lt-to-ne: a < b => a != b
        rel.le-to-lt: a <= b => a < b
        rel.le-to-gt: a <= b => a > b
        rel.le-to-ge: a <= b => a >= b
        rel.le-to-eq: a <= b => a == b
        rel.le-to-ne: a <= b => a != b
        rel.gt-to-ge: a > b => a >= b
        rel.gt-to-le: a > b => a <= b
        rel.gt-to-lt: a > b => a < b
        rel.gt-to-eq: a > b => a == b
        rel.gt-to-ne: a > b => a != b
        rel.ge-to-gt: a >= b => a > b
        rel.ge-to-lt: a >= b => a < b
        rel.ge-to-le: a >= b => a <= b
        rel.ge-to-eq: a >= b => a == b
        rel.ge-to-ne: a >= b => a != b
        eq.eq-to-ne: a == b => a != b
        eq.eq-to-lt: a == b => a < b
        eq.eq-to-le: a == b => a <= b
        eq.eq-to-gt: a == b => a > b
        eq.eq-to-ge: a == b => a >= b
        eq.ne-to-eq: a != b => a == b
        eq.ne-to-lt: a != b => a < b
        eq.ne-to-le: a != b => a <= b
        eq.ne-to-gt: a != b => a > b
        eq.ne-to-ge: a != b => a >= b
        eq.eq-to-ne: s == t => s != t
        eq.eq-to-ne: t == null => t != null
        eq.ne-to-eq: null != t => null == t
        eq.eq-to-ne: t == default => t != default
        eq.eq-to-ne: f == true => f != true
        eq.eq-to-ne: n == null => n != null
        eq.eq-to-ne: null == n => null != n
        eq.eq-to-ne: n == default => n != default
        eq.eq-to-ne: n == 1 => n != 1
        eq.eq-to-lt: n == 1 => n < 1
        eq.eq-to-le: n == 1 => n <= 1
        eq.eq-to-gt: n == 1 => n > 1
        eq.eq-to-ge: n == 1 => n >= 1
        """);

    [Fact]
    public void Only_numbers_have_a_next_literal() =>
        ((ConstantMutator.MakeLiteral(1, null)?.ToString(), ConstantMutator.MakeLiteral("1", 2), ConstantMutator.MakeLiteral(int.MaxValue, null))).ShouldBe(("2", null, null));
}

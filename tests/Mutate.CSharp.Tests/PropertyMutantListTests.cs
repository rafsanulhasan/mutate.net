using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>What the mutators for FsCheck and CsCheck tests make of every form they handle, and of the forms they leave alone.</summary>
public sealed class PropertyMutantListTests
{
    [Fact]
    public void Swapped_operands_and_arguments() => MutantList.Check(
        """
        using System;
        using System.Numerics;
        public class Money(int a, int b) { public int A => a; public int B => b; public static Money operator -(Money x, Money y) => x; public int CompareTo(string s) => 1; public int CompareTo(Money m) => 1; }
        public class MyException(string a, string b) : Exception(a + b);
        public class Item { public Item(string a, string b) { } }
        public static class C
        {
            private static int F(int a, int b, string c) => a;
            private static int G(string c, int a, int b) => a;
            private static int H(object a, object b) => 1;
            private static int I(int a, params int[] b) => a;
            private static int J(ref int a, int b, int c) => a;
            private static int J2(int a, int b, ref int c) => a;
            private static int K(int a, int b) => a;
            private static int L(int[] a, params int[] b) => 1;
            private static int Combine(int a, int b) => a;
            private static int AreEquivalent(int a, int b) => a;
            private static int N(string a, string b = "") => 1;
            private static int O(string a, int b, int c = 0) => 1;
            private static int Q(long a, long b) => 1;
            private static string Q(long a, int b) => ""; // what Q(l, a) calls, of another type

            public static void M(int a, int b, long l, string s, string t, Money m, Money n, Func<int, int, int>? f, double d, int[] xs)
            {
                object[] values =
                [
                    a - b, a / b, a % b, a + b, a * b, s + t, s + a, s + s, a - a, a - l, m - n, a - b * 2, d / 2.0, (a + b) - a, -a - b, "x" + s,
                    a.CompareTo(b), a.CompareTo(a + b), s.CompareTo(t), m.CompareTo("x"), m.CompareTo(n), a.CompareTo(value: b), (a + b).CompareTo(a),
                    F(a, b, s), G(s, a, b), H(a, b), I(a, b), J(ref a, b, 1), J2(b, a, ref a), K(a, a), K(b: a, a: b), K(a, b: b), L(xs, xs), Combine(a, b), AreEquivalent(a, b), Math.Max(a, b), Math.Pow(d, 2.0), N(s),
                    new Money(a, b), new Item(s, t), new MyException(s, t), string.Equals(s, t), BigInteger.GreatestCommonDivisor(a, b), f?.Invoke(a, b) ?? 0, f!(a, b), s.Replace("a", "b"), s?.Replace("a", "b") ?? "",
                    HashCode.Combine(a, b), object.ReferenceEquals(s, t), Math.Clamp(a, b, 3),
                ];
                values = [I(a, b, 1), O(s, a), Q(a, l)];
                Money implicitly = new(a, b);
                s += t;
                _ = new string('a', 2);
                _ = new Item(s, t) { };
            }
        }
        """,
        ["property.algebra."],
        ["property.algebra.*"],
        """
        property.algebra.swap-operands: a + b => b + a
        property.algebra.swap-operands: a - b => b - a
        property.algebra.swap-operands: a / b => b / a
        property.algebra.swap-operands: a % b => b % a
        property.algebra.swap-operands: s + t => t + s
        property.algebra.swap-operands: m - n => n - m
        property.algebra.swap-operands: a - b * 2 => (b * 2) - a
        property.algebra.swap-operands: d / 2.0 => 2.0 / d
        property.algebra.swap-operands: (a + b) - a => a - (a + b)
        property.algebra.swap-operands: -a - b => b - (-a)
        property.algebra.swap-operands: "x" + s => s + "x"
        property.algebra.reverse-compare: a.CompareTo(b) => b.CompareTo(a)
        property.algebra.reverse-compare: a.CompareTo(a + b) => (a + b).CompareTo(a)
        property.algebra.reverse-compare: s.CompareTo(t) => t.CompareTo(s)
        property.algebra.reverse-compare: m.CompareTo(n) => n.CompareTo(m)
        property.algebra.reverse-compare: (a + b).CompareTo(a) => a.CompareTo((a + b))
        property.algebra.swap-arguments: F(a, b, s) => F(b, a, s)
        property.algebra.swap-arguments: G(s, a, b) => G(s, b, a)
        property.algebra.swap-arguments: J(ref a, b, 1) => J(ref a, 1, b)
        property.algebra.swap-arguments: J2(b, a, ref a) => J2(a, b, ref a)
        property.algebra.swap-arguments: Math.Pow(d, 2.0) => Math.Pow(2.0, d)
        property.algebra.swap-arguments: new Money(a, b) => new Money(b, a)
        property.algebra.swap-arguments: new Item(s, t) => new Item(t, s)
        property.algebra.swap-arguments: f!(a, b) => f!(b, a)
        property.algebra.swap-arguments: s.Replace("a", "b") => s.Replace("b", "a")
        property.algebra.swap-arguments: Math.Clamp(a, b, 3) => Math.Clamp(b, a, 3)
        property.algebra.swap-arguments: new(a, b) => new global::Money(b, a)
        property.algebra.swap-arguments: new Item(s, t) { } => new Item(t, s) { }
        """);

    [Fact]
    public void Arguments_of_methods_without_an_order_stay()
    {
        string[] names =
        [
            "Min", "Max", "MinMagnitude", "MaxMagnitude", "BigMul", "Equals", "ReferenceEquals", "SequenceEqual", "SetEquals", "Combine", "Swap", "Hypot",
            "GreatestCommonDivisor", "Gcd", "GCD", "Lcm", "LCM", "Divide",
        ];
        CSharpMutationResult result = TestCompiler.Mutate(
            $"public static class C {{ {string.Concat(names.Select(n => $"public static int {n}(int a, int b) => {n}(a, b); "))} }}",
            new MutationFilter { IncludeMutators = ["property.algebra.*"], ExcludeMutators = ["block.*"] });

        Assert.Equal("Divide(b, a)", Assert.Single(result.Mutants, m => m.MutatorId.StartsWith("property.", StringComparison.Ordinal)).ReplacementText);
    }

    [Fact]
    public void A_lock_around_reads_only_stays()
    {
        string[] names =
        [
            "Contains", "ContainsKey", "ContainsValue", "TryGetValue", "TryPeek", "Peek", "ToArray", "ToList", "ToDictionary", "ToHashSet", "ToText", "Equals",
            "Count", "Any", "All", "First", "FirstOrDefault", "Last", "LastOrDefault", "Single", "SingleOrDefault", "Sum", "Min", "Max", "Select", "Where", "OrderBy",
            "OrderByDescending", "IndexOf", "BinarySearch", "Find", "Exists", "AsReadOnly", "GetEnumerator", "ElementAt", "ToString", "GetHashCode",
        ];
        CSharpMutationResult result = TestCompiler.Mutate(
            $"public class C {{ private readonly object _gate = new(); {string.Concat(names.Select(n => $"public int {n}(int a) {{ lock (_gate) {{ return {n}(a); }} }} "))} }}",
            new MutationFilter { IncludeMutators = ["property.parallel.*"] });

        Assert.Equal("lock (_gate) { return ToText(a); }", Assert.Single(result.Mutants, m => m.MutatorId.StartsWith("property.", StringComparison.Ordinal)).OriginalText);
    }

    [Fact]
    public void Equality_members() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        public sealed class Block(int a, string b, object? c)
        {
            private int A => a; private string B => b; private object? D => c;
            public bool Equals(Block? other) { if (other is null) { return false; } return other != null && (A == other.A && B == other.B) && Equals(D, other.D) && true && other is object && other is { A: > 0 }; }
            public override bool Equals(object? obj) => obj is Block other && Equals(other);
            public override int GetHashCode() { return HashCode.Combine(A, B); }
            public static bool operator ==(Block? x, Block? y) => (x!.A == y!.A) && x.B == y.B;
            public static bool operator !=(Block? x, Block? y) => !(x == y);
            public static bool Equals(Block x, Block y) => x.A == y.A;
            public bool Equals() => A == 1 && B == "x";
            public int GetHashCode(int a, int b) => a + b;
            public static int GetHashCode(string s) => s.Length + 1;
            public bool Same(Block other) => A == other.A && B == other.B;
        }
        public struct Point : IEquatable<Point>
        {
            public int X, Y;
            public bool Equals(Point other) => X == other.X && (Y == other.Y);
            public override bool Equals(object? obj) => obj is Point && false;
            public override int GetHashCode() => X;
            public static bool operator ==(Point a, Point b) => a.X == b.X && a.Y == b.Y;
            public static bool operator !=(Point a, Point b) => !a.Equals(b);
        }
        public sealed class Comparer : IEqualityComparer<string>
        {
            public bool Equals(string? x, string? y) => x?.Length == y?.Length && (x!.Length > 0 || y!.Length > 1);
            public int GetHashCode(string s) => s.Length;
            public string Equals(string only) => only;
        }
        public sealed class Local
        {
            public override bool Equals(object? obj) { Func<int, bool> f = n => { return n == 1 && n == 2; }; return f(1); }
            public override int GetHashCode() { return Get(); int Get() { return 1 + 2; } }
        }
        public sealed class Small { private readonly byte _b = 1; public override int GetHashCode() => _b; }
        public sealed class Loose { public long GetHashCode(long a) => a; public override bool Equals(object? obj) => true; public override int GetHashCode() => throw new Exception(); }
        """,
        ["property.equality."],
        ["property.equality.*"],
        """
        property.equality.reference-equals: other != null && (A == other.A && B == other.B) && Equals(D, other.D) && true && other is object && other is { A: > 0 } => global::System.Object.ReferenceEquals(this, other)
        property.equality.ignore-member: A == other.A => true
        property.equality.ignore-member: B == other.B => true
        property.equality.ignore-member: Equals(D, other.D) => true
        property.equality.ignore-member: Equals(other) => true
        property.equality.identity-hash: HashCode.Combine(A, B) => global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this)
        property.equality.reference-equals: (x!.A == y!.A) && x.B == y.B => global::System.Object.ReferenceEquals(x, y)
        property.equality.ignore-member: (x!.A == y!.A) => true
        property.equality.ignore-member: x.B == y.B => true
        property.equality.reference-equals: x.A == y.A => global::System.Object.ReferenceEquals(x, y)
        property.equality.ignore-member: A == 1 => true
        property.equality.ignore-member: B == "x" => true
        property.equality.ignore-member: X == other.X => true
        property.equality.ignore-member: (Y == other.Y) => true
        property.equality.identity-hash: X => global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this)
        property.equality.ignore-member: a.X == b.X => true
        property.equality.ignore-member: a.Y == b.Y => true
        property.equality.reference-equals: x?.Length == y?.Length && (x!.Length > 0 || y!.Length > 1) => global::System.Object.ReferenceEquals(x, y)
        property.equality.ignore-member: x?.Length == y?.Length => true
        property.equality.ignore-member: (x!.Length > 0 || y!.Length > 1) => true
        property.equality.identity-hash: s.Length => global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(s)
        property.equality.reference-equals: f(1) => global::System.Object.ReferenceEquals(this, obj)
        property.equality.identity-hash: Get() => global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this)
        """);

    [Fact]
    public void Swapped_statements() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        public class C
        {
            private int _n; private int[] _items = [1]; private C? _next; private List<int> _list = []; public int P { get; set; } public event Action? E;
            private void Do() { }
            public void Assigns(int x) { Console.Write(1); x += 1; x *= 2; x -= 3; Console.Write(2); }
            public void SecondWrites(int x) { P = x; x = 2; }
            public void Increment(int x) { x++; ++x; }
            public void Prefix(int x) { ++x; P = x; }
            public void ThisField(int x) { this._n = x; _n += 1; }
            public void Element(int x) { _items[0] = 1; _items[0] = x; }
            public void Member(int x) { _next!._n = 1; _next = null; }
            public void Call(int x) { _list.Add(1); _list.Add(2); }
            public void Independent(int x) { _n = 1; P = 2; }
            public void Same(int x) { x++; x++; }
            public void OwnCall() { Do(); Do(); Do(); }
            public void Static() { Console.Write(1); Console.Write(2); }
            public void CallResult() { Make().P = 1; Make().P = 2; }
            private C Make() => this;
            public void Out() { int.TryParse("1", out int a); a += 1; a -= 2; }
            public void Declares(Dictionary<int, int> d) { d.TryGetValue(1, out int a); d.Add(2, a); }
            public void Lambda(int x) { _list.ForEach(v => { int.TryParse("1", out int q); _n = q; }); _list.Add(1); }
            public void NotNeighbours(int x) { x += 1; if (x > 1) { x = 3; } x *= 2; }
            public void Shadow(int x) { x = 1; Console.Write(new { x = 2 }); }
            public void Awaited(int x) { E += null; E -= null; }
            public void Single(int x) { x = 1; }
            public void Discard(int x) { _ = x; _ = P; }
            public Action Value() => () => { _n = 1; _n = 2; };
        }
        """,
        ["property.metamorphic."],
        ["property.metamorphic.*"],
        """
        property.metamorphic.swap-statements: { Console.Write(1); x += 1; x *= 2; x -= 3; Console.Write(2); } => { Console.Write(1); x *= 2; x += 1; x -= 3; Console.Write(2); }
        property.metamorphic.swap-statements: { P = x; x = 2; } => { x = 2; P = x; }
        property.metamorphic.swap-statements: { x++; ++x; } => { ++x; x++; }
        property.metamorphic.swap-statements: { ++x; P = x; } => { P = x; ++x; }
        property.metamorphic.swap-statements: { this._n = x; _n += 1; } => { _n += 1; this._n = x; }
        property.metamorphic.swap-statements: { _items[0] = 1; _items[0] = x; } => { _items[0] = x; _items[0] = 1; }
        property.metamorphic.swap-statements: { _next!._n = 1; _next = null; } => { _next = null; _next!._n = 1; }
        property.metamorphic.swap-statements: { _list.Add(1); _list.Add(2); } => { _list.Add(2); _list.Add(1); }
        property.metamorphic.swap-statements: { int.TryParse("1", out int a); a += 1; a -= 2; } => { int.TryParse("1", out int a); a -= 2; a += 1; }
        property.metamorphic.swap-statements: { _list.ForEach(v => { int.TryParse("1", out int q); _n = q; }); _list.Add(1); } => { _list.Add(1); _list.ForEach(v => { int.TryParse("1", out int q); _n = q; }); }
        property.metamorphic.swap-statements: { _n = 1; _n = 2; } => { _n = 2; _n = 1; }
        """);

    [Fact]
    public void Removed_synchronization() => MutantList.Check(
        """
        using System;
        using System.Collections.Concurrent;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading;
        public static class Mine { public static int Increment(ref int a) => a; public static int GetOrAdd(int a, int b) => a; }
        public class C
        {
            private readonly object _gate = new(); private int _n; private int[] _items = [1]; private readonly List<int> _list = []; private C? _next;
            private void Touch() { }
            public void Assigns() { lock (_gate) { _n = 1; } }
            public void Compound() { lock (_gate) _n += 1; }
            public void Element() { lock (_gate) { _items[0] = 1; } }
            public void PostIncrement() { lock (_gate) { _n++; } }
            public void PreIncrement() { lock (_gate) { ++_n; } }
            public void PreDecrement() { lock (_gate) { --_n; } }
            public void Calls() { lock (_gate) { Touch(); } }
            public void Adds() { lock (_gate) { _list.Add(1); } }
            public void OuterLocal() { int x = 0; lock (_gate) { x = 1; } Console.Write(x); }
            public void Swap(int a, int b) { lock (_gate) { (a, b) = (b, a); } }
            public int Reads() { lock (_gate) { return _n; } }
            public int OwnLocal() { lock (_gate) { int x; x = 1; x++; ++x; x += 2; (x, int y) = (2, 3); (int p, int q) = (1, 2); return x + y + p + q; } }
            public int Mixed() { lock (_gate) { int x; (x, _n) = (1, 2); return x; } }
            public int Pure() { lock (_gate) { return Math.Max(_list.Count, _list.IndexOf(1)) + "a".Length + "a".Trim().Length + -_n + (_next!._n) + (int)MathF.Abs(1f); } }
            public bool Queries() { lock (_gate) { return _list.Contains(1) && _list.Any() && _list.Where(x => x > 1).ToList().Count > 0; } }
            public object Initializer() { lock (_gate) { return new C { _n = 1 }; } }

            private long _l; private uint _u; private ulong _ul; private string? _s; private double _d; private object? _o; private byte _b; private nint _p;
            public void Interlock()
            {
                Interlocked.Increment(ref _n); Interlocked.Increment(ref _l); Interlocked.Increment(ref _u); Interlocked.Increment(ref _ul);
                Interlocked.Decrement(ref _n); Interlocked.Add(ref _n, 2); Interlocked.Exchange(ref _s, "a"); Interlocked.CompareExchange(ref _s, "a", null);
                Interlocked.Exchange(ref _d, 1.0); Interlocked.CompareExchange(ref _d, 1.0, 2.0); Interlocked.Exchange(ref _o, 1); Interlocked.CompareExchange(ref _b, 1, 2); Interlocked.And(ref _n, 1); Interlocked.Read(ref _l);
                Interlocked.Add(location1: ref _n, value: 3); Interlocked.Add(ref _n, value: 4); Mine.Increment(ref _n); Interlocked.MemoryBarrier(); Interlocked.Exchange(ref _p, 1);
            }
            public int Expression() => Interlocked.Increment(ref _n);
            public void VoidExpression() => Interlocked.Increment(ref _n);

            public void Dictionary(ConcurrentDictionary<string, int> d, ConcurrentDictionary<string, int>? m, Dictionary<string, int> plain)
            {
                d.GetOrAdd("a", 1); d.GetOrAdd("a", k => 1); d.GetOrAdd("a", (k, v) => v, 2); d.AddOrUpdate("a", 1, (k, v) => v); d.AddOrUpdate("a", k => 1, (k, v) => v);
                d.AddOrUpdate("a", (k, x) => x, (k, v, x) => x, 3); d.TryAdd("a", 1); d.TryRemove("a", out _); d.TryUpdate("a", 1, 2); m?.TryAdd("a", 1); plain.TryAdd("a", 1); Mine.GetOrAdd(1, 2);
            }
        }
        """,
        ["property.parallel."],
        ["property.parallel.*"],
        """
        property.parallel.remove-lock: lock (_gate) { _n = 1; } => using (global::MutateNet.Runtime.PropertyMutants.Unlock(_gate)) { _n = 1; }
        property.parallel.remove-lock: lock (_gate) _n += 1; => using (global::MutateNet.Runtime.PropertyMutants.Unlock(_gate)) _n += 1;
        property.parallel.remove-lock: lock (_gate) { _items[0] = 1; } => using (global::MutateNet.Runtime.PropertyMutants.Unlock(_gate)) { _items[0] = 1; }
        property.parallel.remove-lock: lock (_gate) { _n++; } => using (global::MutateNet.Runtime.PropertyMutants.Unlock(_gate)) { _n++; }
        property.parallel.remove-lock: lock (_gate) { ++_n; } => using (global::MutateNet.Runtime.PropertyMutants.Unlock(_gate)) { ++_n; }
        property.parallel.remove-lock: lock (_gate) { --_n; } => using (global::MutateNet.Runtime.PropertyMutants.Unlock(_gate)) { --_n; }
        property.parallel.remove-lock: lock (_gate) { Touch(); } => using (global::MutateNet.Runtime.PropertyMutants.Unlock(_gate)) { Touch(); }
        property.parallel.remove-lock: lock (_gate) { _list.Add(1); } => using (global::MutateNet.Runtime.PropertyMutants.Unlock(_gate)) { _list.Add(1); }
        property.parallel.remove-lock: lock (_gate) { x = 1; } => using (global::MutateNet.Runtime.PropertyMutants.Unlock(_gate)) { x = 1; }
        property.parallel.remove-lock: lock (_gate) { (a, b) = (b, a); } => using (global::MutateNet.Runtime.PropertyMutants.Unlock(_gate)) { (a, b) = (b, a); }
        property.parallel.remove-lock: lock (_gate) { int x; (x, _n) = (1, 2); return x; } => using (global::MutateNet.Runtime.PropertyMutants.Unlock(_gate)) { int x; (x, _n) = (1, 2); return x; }
        property.parallel.interlocked-to-plain: Interlocked.Increment(ref _n) => global::MutateNet.Runtime.PropertyMutants.Increment(ref _n)
        property.parallel.interlocked-to-plain: Interlocked.Increment(ref _l) => global::MutateNet.Runtime.PropertyMutants.Increment(ref _l)
        property.parallel.interlocked-to-plain: Interlocked.Increment(ref _u) => global::MutateNet.Runtime.PropertyMutants.Increment(ref _u)
        property.parallel.interlocked-to-plain: Interlocked.Increment(ref _ul) => global::MutateNet.Runtime.PropertyMutants.Increment(ref _ul)
        property.parallel.interlocked-to-plain: Interlocked.Decrement(ref _n) => global::MutateNet.Runtime.PropertyMutants.Decrement(ref _n)
        property.parallel.interlocked-to-plain: Interlocked.Add(ref _n, 2) => global::MutateNet.Runtime.PropertyMutants.Add(ref _n, 2)
        property.parallel.interlocked-to-plain: Interlocked.Exchange(ref _s, "a") => global::MutateNet.Runtime.PropertyMutants.Exchange(ref _s, "a")
        property.parallel.interlocked-to-plain: Interlocked.CompareExchange(ref _s, "a", null) => global::MutateNet.Runtime.PropertyMutants.CompareExchange(ref _s, "a", null)
        property.parallel.interlocked-to-plain: Interlocked.Exchange(ref _d, 1.0) => global::MutateNet.Runtime.PropertyMutants.Exchange(ref _d, 1.0)
        property.parallel.interlocked-to-plain: Interlocked.CompareExchange(ref _d, 1.0, 2.0) => global::MutateNet.Runtime.PropertyMutants.CompareExchange(ref _d, 1.0, 2.0)
        property.parallel.interlocked-to-plain: Interlocked.Exchange(ref _p, 1) => global::MutateNet.Runtime.PropertyMutants.Exchange(ref _p, 1)
        property.parallel.interlocked-to-plain: Interlocked.Increment(ref _n) => global::MutateNet.Runtime.PropertyMutants.Increment(ref _n)
        property.parallel.interlocked-to-plain: Interlocked.Increment(ref _n) => global::MutateNet.Runtime.PropertyMutants.Increment(ref _n)
        property.parallel.check-then-act: d.GetOrAdd("a", 1) => global::MutateNet.Runtime.PropertyMutants.GetOrAdd(d, "a", 1)
        property.parallel.check-then-act: d.GetOrAdd("a", k => 1) => global::MutateNet.Runtime.PropertyMutants.GetOrAdd(d, "a", k => 1)
        property.parallel.check-then-act: d.AddOrUpdate("a", 1, (k, v) => v) => global::MutateNet.Runtime.PropertyMutants.AddOrUpdate(d, "a", 1, (k, v) => v)
        property.parallel.check-then-act: d.AddOrUpdate("a", k => 1, (k, v) => v) => global::MutateNet.Runtime.PropertyMutants.AddOrUpdate(d, "a", k => 1, (k, v) => v)
        property.parallel.check-then-act: d.TryAdd("a", 1) => global::MutateNet.Runtime.PropertyMutants.TryAdd(d, "a", 1)
        """);

    [Fact]
    public void Slowed_methods() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        public class C
        {
            static C() { for (int i = 0; i < 1; i++) { } }
            ~C() { for (int i = 0; i < 1; i++) { } }
            public C(int a) { for (int i = 0; i < 1; i++) { } }
            public int Get { get { while (true) { return 1; } } }
            public void Each(int[] xs) { foreach (int x in xs) { } }
            public void EachPair((int, int)[] xs) { foreach ((int x, int y) in xs) { } }
            public void Do() { do { } while (false); }
            public void None() { Console.Write(1); }
            public async Task Async() { for (int i = 0; i < 1; i++) { await Task.Yield(); } }
            public IEnumerable<int> Yields() { for (int i = 0; i < 1; i++) { yield return i; } }
            public void InLambda() { Action a = () => { for (int i = 0; i < 1; i++) { } }; a(); }
            public void InLocal() { Local(); void Local() { for (int i = 0; i < 1; i++) { } } }
            public void YieldInLocal() { for (int i = 0; i < 1; i++) { } Local(); IEnumerable<int> Local() { yield return 1; } }
        }
        """,
        ["property.performance."],
        ["property.performance.*"],
        """
        property.performance.slow-down: { for (int i = 0; i < 1; i++) { } } => { using (global::MutateNet.Runtime.PropertyMutants.Slow()) { for (int i = 0; i < 1; i++) { } } }
        property.performance.slow-down: { while (true) { return 1; } } => { using (global::MutateNet.Runtime.PropertyMutants.Slow()) { while (true) { return 1; } } }
        property.performance.slow-down: { foreach (int x in xs) { } } => { using (global::MutateNet.Runtime.PropertyMutants.Slow()) { foreach (int x in xs) { } } }
        property.performance.slow-down: { foreach ((int x, int y) in xs) { } } => { using (global::MutateNet.Runtime.PropertyMutants.Slow()) { foreach ((int x, int y)in xs) { } } }
        property.performance.slow-down: { do { } while (false); } => { using (global::MutateNet.Runtime.PropertyMutants.Slow()) { do { } while (false); } }
        property.performance.slow-down: { for (int i = 0; i < 1; i++) { } Local(); IEnumerable<int> Local() { yield return 1; } } => { using (global::MutateNet.Runtime.PropertyMutants.Slow()) { for (int i = 0; i < 1; i++) { } Local(); IEnumerable<int> Local() { yield return 1; } } }
        """);

    [Fact]
    public void Numeric_drift() => MutantList.Check(
        """
        using System;
        public static class Mine { public static double Round(double d, int n) => d; public enum MidpointRounding { ToEven } }
        public class C(double d, decimal m, float f)
        {
            public object[] M() => [Math.Round(d), Math.Round(d + 1, 2), MathF.Round(f), decimal.Round(m, 1), double.Round(d), Math.Round(digits: 1, value: d), Math.Floor(d), Mine.Round(d, 1),
                MidpointRounding.ToEven, MidpointRounding.AwayFromZero, MidpointRounding.ToZero, Mine.MidpointRounding.ToEven, Math.Round(m, 1)];
            public double Returned() { return d * 2; }
            public double Arrow() => d;
            public double Property => d + 1;
            public double Literal() => 1.5;
            public double Switched(int a) => a switch { 1 => 2.0, _ => 3.0 };
            public float Single() => f;
            public int Converted() => (int)d;
            public double Widened() => f;
            public double FromLambda() { Func<double> g = () => { return d; }; return g(); }
            public double Throws() => throw new Exception();
        }
        """,
        ["property.regression."],
        ["property.regression.*"],
        """
        property.regression.single-precision: d => (double)(float)(d)
        property.regression.remove-rounding: Math.Round(d) => d
        property.regression.remove-rounding: Math.Round(d + 1, 2) => (d + 1)
        property.regression.remove-rounding: MathF.Round(f) => f
        property.regression.remove-rounding: decimal.Round(m, 1) => m
        property.regression.remove-rounding: double.Round(d) => d
        property.regression.midpoint-rounding: MidpointRounding.ToEven => MidpointRounding.AwayFromZero
        property.regression.midpoint-rounding: MidpointRounding.AwayFromZero => MidpointRounding.ToEven
        property.regression.remove-rounding: Math.Round(m, 1) => m
        property.regression.single-precision: d * 2 => (double)(float)(d * 2)
        property.regression.single-precision: d => (double)(float)(d)
        property.regression.single-precision: d + 1 => (double)(float)(d + 1)
        property.regression.single-precision: g() => (double)(float)(g())
        """);

    [Fact]
    public void Wrong_states() => MutantList.Check(
        """
        using System;
        public enum State { Draft, Sent, Settled }
        public enum One { Only }
        public enum Alias { A = 1, Same = 1, B = 2 }
        [Flags] public enum Options { A = 1, B = 2 }
        public static class Constants { public const int X = 1; public const int Y = 2; }
        public class C
        {
            private State _state = State.Draft;
            public State Return() { return State.Sent; }
            public State Arrow() => State.Settled;
            public void Assign() { _state = State.Sent; }
            public void Pass() { Take(State.Draft); }
            public State Conditional(bool f) => f ? State.Draft : (State.Sent);
            public State Switch(int a) => a switch { 1 => State.Draft, _ => State.Sent };
            public State FromState(State s) => s switch { State.Draft => State.Sent, _ => s };
            public int Governing() => State.Draft switch { State.Draft => 1, _ => 2 };
            public bool Compared(State s) => s == State.Draft;
            public bool ComparedInCondition(State s) => (s == State.Draft ? 1 : 2) > 1;
            public One Single() => One.Only;
            public Alias First() => Alias.A;
            public Alias Last() => Alias.B;
            public Options Flags() => Options.A;
            public DayOfWeek Foreign() => DayOfWeek.Monday;
            public int Constant() => Constants.X;
            public object[] Listed() => [State.Draft];
            private void Take(State s) { }
        }
        """,
        ["property.specification."],
        ["property.specification.*"],
        """
        property.specification.wrong-state: State.Draft => State.Sent
        property.specification.wrong-state: State.Sent => State.Settled
        property.specification.wrong-state: State.Settled => State.Draft
        property.specification.wrong-state: State.Sent => State.Settled
        property.specification.wrong-state: State.Draft => State.Sent
        property.specification.wrong-state: State.Draft => State.Sent
        property.specification.wrong-state: State.Sent => State.Settled
        property.specification.wrong-state: State.Draft => State.Sent
        property.specification.wrong-state: State.Sent => State.Settled
        property.specification.wrong-state: State.Sent => State.Settled
        property.specification.wrong-state: Alias.A => Alias.B
        property.specification.wrong-state: Alias.B => Alias.A
        """);

    [Fact]
    public void A_dictionary_without_TryAdd_as_in_NET_Framework_keeps_its_writes() => MutantList.Check(
        """
        namespace System.Collections.Generic { public class Dictionary<TKey, TValue> { public TValue this[TKey key] { get => default!; set { } } } }
        public static class C { public static void M(System.Collections.Generic.Dictionary<int, int> d) { d[1] = 2; } }
        """,
        ["property.stateful."],
        ["property.stateful.*"],
        "");

    [Fact]
    public void Changes_that_show_after_several_operations() => MutantList.Check(
        """
        using System;
        using System.Collections.Concurrent;
        using System.Collections.Generic;
        using System.Collections.Immutable;
        public class C
        {
            public void Lists(List<int> list, IList<int> ilist, ImmutableList<int> immutable, ImmutableArray<int> array, LinkedList<int> linked, HashSet<int> set, ICollection<int> other, int n, List<int>? maybe)
            {
                list.Add(1); ilist.Add(2); immutable = immutable.Add(3); array = array.Add(4); set.Add(5); other.Add(6);
                list.Insert(0, 7); list.Insert(1, 8); list.Insert(n, 9); ilist.Insert(0, 10); immutable = immutable.Insert(0, 11); array = array.Insert(0, 12);
                list.RemoveAt(0); list.RemoveAt(1); ilist.RemoveAt(0); immutable = immutable.RemoveAt(0); array = array.RemoveAt(0); list.RemoveAt(list.Count - 1);
                Make().RemoveAt(0); Make().Add(13); list.Add(item: 14); maybe?.Add(15); list.Clear(); list.AddRange([16]);
                linked.AddFirst(17); linked.AddLast(18); linked.RemoveFirst(); linked.RemoveLast(); linked.AddAfter(linked.First!, 19); linked.Clear();
            }
            private List<int> _own = [];
            private List<int> Make() => _own;
            public void Own() { _own.RemoveAt(0); this._own.RemoveAt(0); }

            public void Dictionaries(Dictionary<string, int> d, ConcurrentDictionary<string, int> c, IDictionary<string, int> i, SortedDictionary<string, int> s, int[] a, int[,] grid, List<int> list)
            {
                d["a"] = 1; c["b"] = 2; i["c"] = 3; s["d"] = 4; a[0] = 5; grid[0, 1] = 6; list[0] = 7; d["e"] += 8; int x = d["f"] = 9;
            }
        }
        """,
        ["property.stateful."],
        ["property.stateful.*"],
        """
        property.stateful.other-end: list.Add(1) => list.Insert(0, 1)
        property.stateful.other-end: ilist.Add(2) => ilist.Insert(0, 2)
        property.stateful.other-end: immutable.Add(3) => immutable.Insert(0, 3)
        property.stateful.other-end: array.Add(4) => array.Insert(0, 4)
        property.stateful.other-end: list.Insert(0, 7) => list.Add(7)
        property.stateful.other-end: ilist.Insert(0, 10) => ilist.Add(10)
        property.stateful.other-end: immutable.Insert(0, 11) => immutable.Add(11)
        property.stateful.other-end: array.Insert(0, 12) => array.Add(12)
        property.stateful.other-end: list.RemoveAt(0) => list.RemoveAt(list.Count - 1)
        property.stateful.other-end: ilist.RemoveAt(0) => ilist.RemoveAt(ilist.Count - 1)
        property.stateful.other-end: immutable.RemoveAt(0) => immutable.RemoveAt(immutable.Count - 1)
        property.stateful.other-end: array.RemoveAt(0) => array.RemoveAt(array.Length - 1)
        property.stateful.other-end: Make().Add(13) => Make().Insert(0, 13)
        property.stateful.other-end: linked.AddFirst(17) => linked.AddLast(17)
        property.stateful.other-end: linked.AddLast(18) => linked.AddFirst(18)
        property.stateful.other-end: linked.RemoveFirst() => linked.RemoveLast()
        property.stateful.other-end: linked.RemoveLast() => linked.RemoveFirst()
        property.stateful.other-end: _own.RemoveAt(0) => _own.RemoveAt(_own.Count - 1)
        property.stateful.other-end: this._own.RemoveAt(0) => this._own.RemoveAt(this._own.Count - 1)
        property.stateful.keep-first-value: d["a"] = 1; => d.TryAdd("a", 1);
        property.stateful.keep-first-value: c["b"] = 2; => c.TryAdd("b", 2);
        """);
}

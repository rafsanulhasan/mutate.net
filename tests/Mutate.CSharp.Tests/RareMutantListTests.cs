namespace MutateNet.CSharp.Tests;

/// <summary>Code that the mutators meet rarely, with everything they make of it and everything the equivalent filters drop.</summary>
public sealed class RareMutantListTests
{
    private const string Source =
        """
        using System;
        using System.Collections.Generic;
        using System.Globalization;
        using System.Linq;
        using System.Threading.Tasks;
        public class Rare(int size)
        {
            private int _n = size;
            private readonly List<int> _list = [];
            private static List<int> Make() => new List<int>();
            private static int Two(int a, int b = 2) => a - b;
            private static void Act(int a, int b = 2) { }
            private List<int> Self() => _list;
            public int Named() => Two(a: 1, 3);
            public string Culture(double d) => string.Format(provider: CultureInfo.InvariantCulture, "{0}", d);
            public void Swaps(int k)
            {
                Self().Add(_n);
                _n = k;
                Act(_n);
                _n = 5;
            }
            public async Task Awaits()
            {
                await Task.Delay(_n);
                _n = 6;
            }
            public int Each(int[] a)
            {
                foreach (int x in a) { Act(x); return x; }
                return 0;
            }
            public int EachPair((int, int)[] a)
            {
                foreach (var (x, y) in a) { Act(x); return y; }
                return 0;
            }
            public int Forever(int a)
            {
                while (true) { Act(a); return a; }
            }
            public void Loops(int i)
            {
                for (i += 2; i < 9; Act(i, 3)) { i++; }
                for (; i < 9; Two(i, 3)) { i++; }
                for (; i < 9; Two(i++, 3)) { }
            }
            public int?[] Bindings(string? s, List<int>? l) => [s?.IndexOf("a").CompareTo(1 + 2), l?[_n + 1], l?.First(x => x > 1), s?.Trim().Length + 1, (s?.Trim())?.Length];
            public int Small(sbyte a, byte b, short c, ushort d) => (a + (sbyte)0) + (b + (byte)0) + (c * (short)1) + (d - (ushort)0) + (a - '\0');
            public double Round(int a, double d) => Math.Floor((double)a) + Math.Floor((float)d) + Math.Ceiling((double)(float)a) + (double)Math.Floor((decimal)(a)) + Math.Floor((double)(int)d);
            public const double Big = 1.7976931348623157E+308;
            public double Bigs() => 1.7976931348623157E+308 + 3.4028235E+38F + int.MaxValue + 2147483647 + 9223372036854775807L + 4294967295U;
            public ulong Unsigned() => 18446744073709551615UL - 5UL;
        }
        public class Same
        {
            public virtual bool ShouldRender() => true;
        }
        public class Derived : Same
        {
            public override bool ShouldRender() => 1 > 0;
        }
        public static class Out
        {
            public static bool Try(string s, out int n) { if (s == "a") { n = 1; return true; } n = 0; return false; }
            public static int Pair(bool c)
            {
                int x;
                if (c) { x = 1; } else { return 0; }
                return x;
            }
        }
        """;

    [Fact]
    public void Every_mutant() => MutantList.Check(Source, [""], ["*"],
        """
        initializer.empty-collection-expression-to-default: [] => (global::System.Collections.Generic.List<int>)[default ]
        return.default: a - b => default(int)
        arith.minus-to-plus: a - b => a + b
        property.algebra.swap-operands: a - b => b - a
        return.empty-collection: _list => new global::System.Collections.Generic.List<int>()
        return.default: Two(a: 1, 3) => default(int)
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        constant.to-zero: 3 => 0
        constant.increment: 3 => 4
        constant.negate: 3 => -3
        return.empty-string: string.Format(provider: CultureInfo.InvariantCulture, "{0}", d) => ""
        culture.remove-provider: string.Format(provider: CultureInfo.InvariantCulture, "{0}", d) => string.Format("{0}", d)
        culture.invariant-to-current: CultureInfo.InvariantCulture => CultureInfo.CurrentCulture
        string.to-empty: "{0}" => ""
        block.remove: { Self().Add(_n); _n = k; Act(_n); _n = 5; } => { }
        property.metamorphic.swap-statements: { Self().Add(_n); _n = k; Act(_n); _n = 5; } => { _n = k; Self().Add(_n); Act(_n); _n = 5; }
        statement.remove-void-call: Self().Add(_n); => { }
        property.stateful.other-end: Self().Add(_n) => Self().Insert(0, _n)
        statement.remove-expression: _n = k; => { }
        statement.remove-void-call: Act(_n); => { }
        statement.remove-expression: _n = 5; => { }
        constant.to-zero: 5 => 0
        constant.increment: 5 => 6
        constant.negate: 5 => -5
        block.remove: { await Task.Delay(_n); _n = 6; } => { }
        property.metamorphic.swap-statements: { await Task.Delay(_n); _n = 6; } => { _n = 6; await Task.Delay(_n); }
        statement.remove-expression: await Task.Delay(_n); => { }
        statement.remove-expression: _n = 6; => { }
        constant.to-zero: 6 => 0
        constant.increment: 6 => 7
        constant.negate: 6 => -6
        block.remove: { foreach (int x in a) { Act(x); return x; } return 0; } => { return default!; }
        property.performance.slow-down: { foreach (int x in a) { Act(x); return x; } return 0; } => { using (global::MutateNet.Runtime.PropertyMutants.Slow()) { foreach (int x in a) { Act(x); return x; } return 0; } }
        block.remove: { Act(x); return x; } => { }
        statement.remove-void-call: Act(x); => { }
        return.default: x => default(int)
        constant.zero-to-one: 0 => 1
        block.remove: { foreach (var (x, y) in a) { Act(x); return y; } return 0; } => { return default!; }
        property.performance.slow-down: { foreach (var (x, y) in a) { Act(x); return y; } return 0; } => { using (global::MutateNet.Runtime.PropertyMutants.Slow()) { foreach (var(x, y)in a) { Act(x); return y; } return 0; } }
        block.remove: { Act(x); return y; } => { }
        statement.remove-void-call: Act(x); => { }
        return.default: y => default(int)
        constant.zero-to-one: 0 => 1
        block.remove: { while (true) { Act(a); return a; } } => { return default!; }
        property.performance.slow-down: { while (true) { Act(a); return a; } } => { using (global::MutateNet.Runtime.PropertyMutants.Slow()) { while (true) { Act(a); return a; } } }
        statement.remove-void-call: Act(a); => { }
        return.default: a => default(int)
        block.remove: { for (i += 2; i < 9; Act(i, 3)) { i++; } for (; i < 9; Two(i, 3)) { i++; } for (; i < 9; Two(i++, 3)) { } } => { }
        property.performance.slow-down: { for (i += 2; i < 9; Act(i, 3)) { i++; } for (; i < 9; Two(i, 3)) { i++; } for (; i < 9; Two(i++, 3)) { } } => { using (global::MutateNet.Runtime.PropertyMutants.Slow()) { for (i += 2; i < 9; Act(i, 3)) { i++; } for (; i < 9; Two(i, 3)) { i++; } for (; i < 9; Two(i++, 3)) { } } }
        conditional.to-true: i < 9 => true
        conditional.to-false: i < 9 => false
        conditional.negate: i < 9 => !(i < 9)
        constant.to-zero: 2 => 0
        constant.increment: 2 => 3
        constant.negate: 2 => -2
        rel.lt-to-le: i < 9 => i <= 9
        rel.lt-to-ge: i < 9 => i >= 9
        rel.lt-to-gt: i < 9 => i > 9
        rel.lt-to-eq: i < 9 => i == 9
        rel.lt-to-ne: i < 9 => i != 9
        constant.to-zero: 9 => 0
        constant.increment: 9 => 10
        constant.negate: 9 => -9
        constant.to-zero: 3 => 0
        constant.increment: 3 => 4
        constant.negate: 3 => -3
        statement.remove-expression: i++; => { }
        unary.postinc-to-postdec: i++ => i--
        conditional.to-true: i < 9 => true
        conditional.to-false: i < 9 => false
        conditional.negate: i < 9 => !(i < 9)
        rel.lt-to-le: i < 9 => i <= 9
        rel.lt-to-ge: i < 9 => i >= 9
        rel.lt-to-gt: i < 9 => i > 9
        rel.lt-to-eq: i < 9 => i == 9
        rel.lt-to-ne: i < 9 => i != 9
        constant.to-zero: 9 => 0
        constant.increment: 9 => 10
        constant.negate: 9 => -9
        argument.remove-optional: Two(i, 3) => Two(i)
        property.algebra.swap-arguments: Two(i, 3) => Two(3, i)
        constant.to-zero: 3 => 0
        constant.increment: 3 => 4
        constant.negate: 3 => -3
        statement.remove-expression: i++; => { }
        unary.postinc-to-postdec: i++ => i--
        conditional.to-true: i < 9 => true
        conditional.to-false: i < 9 => false
        conditional.negate: i < 9 => !(i < 9)
        rel.lt-to-le: i < 9 => i <= 9
        rel.lt-to-ge: i < 9 => i >= 9
        rel.lt-to-gt: i < 9 => i > 9
        rel.lt-to-eq: i < 9 => i == 9
        rel.lt-to-ne: i < 9 => i != 9
        constant.to-zero: 9 => 0
        constant.increment: 9 => 10
        constant.negate: 9 => -9
        argument.remove-optional: Two(i++, 3) => Two(i++)
        property.algebra.swap-arguments: Two(i++, 3) => Two(3, i++)
        unary.postinc-to-postdec: i++ => i--
        constant.to-zero: 3 => 0
        constant.increment: 3 => 4
        constant.negate: 3 => -3
        initializer.collection-expression-to-empty: [s?.IndexOf("a").CompareTo(1 + 2), l?[_n + 1], l?.First(x => x > 1), s?.Trim().Length + 1, (s?.Trim())?.Length] => (int? [])[]
        string.to-empty: "a" => ""
        arith.plus-to-minus: 1 + 2 => 1 - 2
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        constant.to-zero: 2 => 0
        constant.increment: 2 => 3
        constant.negate: 2 => -2
        arith.plus-to-minus: _n + 1 => _n - 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        rel.gt-to-ge: x > 1 => x >= 1
        rel.gt-to-le: x > 1 => x <= 1
        rel.gt-to-lt: x > 1 => x < 1
        rel.gt-to-eq: x > 1 => x == 1
        rel.gt-to-ne: x > 1 => x != 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        arith.plus-to-minus: s?.Trim().Length + 1 => s?.Trim().Length - 1
        return.default: (a + (sbyte)0) + (b + (byte)0) + (c * (short)1) + (d - (ushort)0) + (a - '\0') => default(int)
        arith.plus-to-minus: (a + (sbyte)0) + (b + (byte)0) + (c * (short)1) + (d - (ushort)0) + (a - '\0') => (a + (sbyte)0) + (b + (byte)0) + (c * (short)1) + (d - (ushort)0) - (a - '\0')
        arith.plus-to-minus: (a + (sbyte)0) + (b + (byte)0) + (c * (short)1) + (d - (ushort)0) => (a + (sbyte)0) + (b + (byte)0) + (c * (short)1) - (d - (ushort)0)
        arith.plus-to-minus: (a + (sbyte)0) + (b + (byte)0) + (c * (short)1) => (a + (sbyte)0) + (b + (byte)0) - (c * (short)1)
        arith.plus-to-minus: (a + (sbyte)0) + (b + (byte)0) => (a + (sbyte)0) - (b + (byte)0)
        constant.zero-to-one: 0 => 1
        constant.zero-to-one: 0 => 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        property.algebra.swap-operands: d - (ushort)0 => ((ushort)0) - d
        constant.zero-to-one: 0 => 1
        return.default: Math.Floor((double)a) + Math.Floor((float)d) + Math.Ceiling((double)(float)a) + (double)Math.Floor((decimal)(a)) + Math.Floor((double)(int)d) => default(double)
        property.regression.single-precision: Math.Floor((double)a) + Math.Floor((float)d) + Math.Ceiling((double)(float)a) + (double)Math.Floor((decimal)(a)) + Math.Floor((double)(int)d) => (double)(float)(Math.Floor((double)a) + Math.Floor((float)d) + Math.Ceiling((double)(float)a) + (double)Math.Floor((decimal)(a)) + Math.Floor((double)(int)d))
        arith.plus-to-minus: Math.Floor((double)a) + Math.Floor((float)d) + Math.Ceiling((double)(float)a) + (double)Math.Floor((decimal)(a)) + Math.Floor((double)(int)d) => Math.Floor((double)a) + Math.Floor((float)d) + Math.Ceiling((double)(float)a) + (double)Math.Floor((decimal)(a)) - Math.Floor((double)(int)d)
        arith.plus-to-minus: Math.Floor((double)a) + Math.Floor((float)d) + Math.Ceiling((double)(float)a) + (double)Math.Floor((decimal)(a)) => Math.Floor((double)a) + Math.Floor((float)d) + Math.Ceiling((double)(float)a) - (double)Math.Floor((decimal)(a))
        arith.plus-to-minus: Math.Floor((double)a) + Math.Floor((float)d) + Math.Ceiling((double)(float)a) => Math.Floor((double)a) + Math.Floor((float)d) - Math.Ceiling((double)(float)a)
        arith.plus-to-minus: Math.Floor((double)a) + Math.Floor((float)d) => Math.Floor((double)a) - Math.Floor((float)d)
        math.floor-to-ceiling: Math.Floor((float)d) => Math.Ceiling((float)d)
        return.default: 1.7976931348623157E+308 + 3.4028235E+38F + int.MaxValue + 2147483647 + 9223372036854775807L + 4294967295U => default(double)
        property.regression.single-precision: 1.7976931348623157E+308 + 3.4028235E+38F + int.MaxValue + 2147483647 + 9223372036854775807L + 4294967295U => (double)(float)(1.7976931348623157E+308 + 3.4028235E+38F + int.MaxValue + 2147483647 + 9223372036854775807L + 4294967295U)
        constant.to-zero: 1.7976931348623157E+308 => 0D
        constant.negate: 1.7976931348623157E+308 => -1.7976931348623157E+308
        constant.to-zero: 3.4028235E+38F => 0F
        constant.negate: 3.4028235E+38F => -3.4028235E+38F
        constant.to-zero: 2147483647 => 0
        constant.negate: 2147483647 => -2147483647
        constant.to-zero: 9223372036854775807L => 0L
        constant.negate: 9223372036854775807L => -9223372036854775807L
        constant.to-zero: 4294967295U => 0U
        return.default: 18446744073709551615UL - 5UL => default(ulong)
        arith.minus-to-plus: 18446744073709551615UL - 5UL => 18446744073709551615UL + 5UL [CS0220]
        property.algebra.swap-operands: 18446744073709551615UL - 5UL => 5UL - 18446744073709551615UL [CS0220]
        constant.to-zero: 18446744073709551615UL => 0UL
        constant.to-zero: 5UL => 0UL
        constant.increment: 5UL => 6UL
        bool.true-to-false: true => false
        return.default: 1 > 0 => default(bool)
        rel.gt-to-le: 1 > 0 => 1 <= 0
        rel.gt-to-lt: 1 > 0 => 1 < 0
        rel.gt-to-eq: 1 > 0 => 1 == 0
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        constant.zero-to-one: 0 => 1
        conditional.to-true: s == "a" => true
        conditional.to-false: s == "a" => false
        conditional.negate: s == "a" => !(s == "a")
        eq.eq-to-ne: s == "a" => s != "a"
        string.to-empty: "a" => ""
        block.remove: { n = 1; return true; } => { }
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        bool.true-to-false: true => false
        constant.zero-to-one: 0 => 1
        bool.false-to-true: false => true
        block.remove: { int x; if (c) { x = 1; } else { return 0; } return x; } => { return default!; }
        conditional.to-true: c => true
        conditional.to-false: c => false
        conditional.negate: c => !(c)
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        block.remove: { return 0; } => { } [CS0165]
        constant.zero-to-one: 0 => 1
        return.default: x => default(int)
        """);

    [Fact]
    public void Every_equivalent_mutant() => MutantList.CheckEquivalent(Source,
        """
        49 arithmetic-identity arith.plus-to-minus: a + (sbyte)0 => a - (sbyte)0
        49 arithmetic-identity arith.plus-to-minus: b + (byte)0 => b - (byte)0
        49 arithmetic-identity arith.mul-to-div: c * (short)1 => c / (short)1
        49 arithmetic-identity arith.minus-to-plus: d - (ushort)0 => d + (ushort)0
        49 arithmetic-identity arith.minus-to-plus: a - '\0' => a + '\0'
        50 round-integer math.floor-to-ceiling: Math.Floor((double)a) => Math.Ceiling((double)a)
        50 round-integer math.ceiling-to-floor: Math.Ceiling((double)(float)a) => Math.Floor((double)(float)a)
        50 round-integer math.floor-to-ceiling: Math.Floor((decimal)(a)) => Math.Ceiling((decimal)(a))
        50 round-integer math.floor-to-ceiling: Math.Floor((double)(int)d) => Math.Ceiling((double)(int)d)
        52 constant-value arith.plus-to-minus: 1.7976931348623157E+308 + 3.4028235E+38F + int.MaxValue + 2147483647 + 9223372036854775807L + 4294967295U => 1.7976931348623157E+308 + 3.4028235E+38F + int.MaxValue + 2147483647 + 9223372036854775807L - 4294967295U
        52 constant-value arith.plus-to-minus: 1.7976931348623157E+308 + 3.4028235E+38F + int.MaxValue + 2147483647 + 9223372036854775807L => 1.7976931348623157E+308 + 3.4028235E+38F + int.MaxValue + 2147483647 - 9223372036854775807L
        52 constant-value arith.plus-to-minus: 1.7976931348623157E+308 + 3.4028235E+38F + int.MaxValue + 2147483647 => 1.7976931348623157E+308 + 3.4028235E+38F + int.MaxValue - 2147483647
        52 constant-value arith.plus-to-minus: 1.7976931348623157E+308 + 3.4028235E+38F + int.MaxValue => 1.7976931348623157E+308 + 3.4028235E+38F - int.MaxValue
        52 constant-value arith.plus-to-minus: 1.7976931348623157E+308 + 3.4028235E+38F => 1.7976931348623157E+308 - 3.4028235E+38F
        61 constant-value rel.gt-to-ge: 1 > 0 => 1 >= 0
        """);

    [Fact]
    public void Top_level_statements() => MutantList.Check(
        """
        int n = args.Length;
        if (n > 1) { System.Console.WriteLine(n); return 3; }
        int[] a = [n];
        return a.Length > 2 ? 1 : Twice(n);
        static int Twice(int x) { return x * 2; }
        """,
        [""], ["*"],
        """
        conditional.to-true: n > 1 => true
        conditional.to-false: n > 1 => false
        conditional.negate: n > 1 => !(n > 1)
        rel.gt-to-ge: n > 1 => n >= 1
        rel.gt-to-le: n > 1 => n <= 1
        rel.gt-to-lt: n > 1 => n < 1
        rel.gt-to-eq: n > 1 => n == 1
        rel.gt-to-ne: n > 1 => n != 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        block.remove: { System.Console.WriteLine(n); return 3; } => { }
        statement.remove-void-call: System.Console.WriteLine(n); => { }
        constant.to-zero: 3 => 0
        constant.increment: 3 => 4
        constant.negate: 3 => -3
        initializer.collection-expression-to-empty: [n] => (int[])[]
        conditional.to-true: a.Length > 2 => true
        conditional.to-false: a.Length > 2 => false
        conditional.negate: a.Length > 2 => !(a.Length > 2)
        rel.gt-to-ge: a.Length > 2 => a.Length >= 2
        rel.gt-to-le: a.Length > 2 => a.Length <= 2
        rel.gt-to-lt: a.Length > 2 => a.Length < 2
        rel.gt-to-eq: a.Length > 2 => a.Length == 2
        rel.gt-to-ne: a.Length > 2 => a.Length != 2
        constant.to-zero: 2 => 0
        constant.increment: 2 => 3
        constant.negate: 2 => -2
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        block.remove: { return x * 2; } => { return default!; }
        return.default: x * 2 => default(int)
        arith.mul-to-div: x * 2 => x / 2
        constant.to-zero: 2 => 0
        constant.increment: 2 => 3
        constant.negate: 2 => -2
        """, output: Microsoft.CodeAnalysis.OutputKind.ConsoleApplication);

    [Fact]
    public void Without_a_preprocessor_symbol_a_ValueTask_is_awaited_as_it_is() => Assert.Equal(
        [("async.configure-await-capture", "t.ConfigureAwait(false)")],
        TestCompiler.Mutate(
            """
            using System.Threading.Tasks;
            public static class C
            {
                public static async Task<int> M(Task t, ValueTask v, ValueTask<int> w) { await t.ConfigureAwait(false); await v.ConfigureAwait(false); return await w.ConfigureAwait(false); }
            }
            """).Mutants.Where(m => m.MutatorId.StartsWith("async.", StringComparison.Ordinal)).Select(m => (m.MutatorId, m.OriginalText)));

    [Fact]
    public void Namesakes_members_and_jumps() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        using System.Diagnostics.CodeAnalysis;
        using System.Linq;
        using System.Runtime.CompilerServices;
        using System.Threading.Tasks;
        namespace Own
        {
            public enum MidpointRounding { ToZero, ToEven }
            public static class Enumerable { public static int First(this int[] a) => a[0]; public static int Min(this int[] a) => a[0]; }
            public class Regex(string pattern) { public string Pattern => pattern; }
            public struct EventCallback { public Task InvokeAsync() => Task.CompletedTask; }
            public static class Path { public static string Combine(string a, string b) => a + b; }
            public static class Uses
            {
                public static int Linq(int[] a) => a.First() + Enumerable.Min(a);
                public static string Pattern() => new Regex("a+").Pattern;
                public static MidpointRounding Rounding() => MidpointRounding.ToEven;
                public static Task Call(EventCallback c) => c.InvokeAsync();
            }
        }
        public class Base(int size) { public int Size => size; public Base(string s) : this(s.Length + 1) { } }
        public class Middle(int a) : Base(a + 1) { }
        [Obsolete("old" + "er")]
        public class Leaf : Middle
        {
            private readonly Func<int, int> _f = x => x + 1;
            private int _n;
            private EventHandler? _handler;
            public Leaf(int a) : base(a - 1) => _n = a;
            public Leaf() : this(3) { }
            ~Leaf() => _n--;
            public event EventHandler Changed { add { _handler += value; } remove => _handler -= value; }
            public int this[int i] => _n + i;
            public int this[string s] { get => _n - s.Length; set => _n = value + 1; }
            public int Lazy => _f(_n);
            [DoesNotReturn] private static void Fail() => throw new InvalidOperationException("no");
            public int Never(int a) { if (a > 0) { Fail(); } return a; }
            public void Null(Leaf? other) { other?._n = 5; other?._n += 2; other!._n++; --_n; ++_n; _n--; }
            public async ValueTask Later(Task t) => await t;
            public async Task Now(Task t) => await t;
            public async Task<int> Value(Task<int> t) => await t;
            public Func<Task> Lambda(Task t) => async () => await t;
            public Action Do(List<int> l) => () => l.Clear();
            public Func<int> Get() => () => { return _n; };
            public static string Name([CallerMemberName] string? n = null, int k = 1) => n + k;
            public string Caller() => Name("x", 2) + Name("y") + nameof(Leaf);
        }
        public static class Flow
        {
            public static int Goto(int a)
            {
                const int K = 1 + 2;
                if (a > K) goto end;
                a++;
                switch (a) { case 1: goto case 2; case 2: a--; break; case > 5: goto default; default: return 0; }
            end:
                return a;
            }
            public static IEnumerable<int> Yields(int[] a)
            {
                foreach (int x in a) { if (x == 0) { yield break; } else if (x == 1) { yield return 1; continue; } try { if (x < 0) { yield break; } } finally { Goto(x); } yield return x; }
            }
            public static int Tries(string s)
            {
                try { return int.Parse(s); } catch (FormatException) when (s.Length > 1) { throw; } catch (Exception e) { throw new ArgumentException("bad", e); } finally { lock (s) { Goto(1); } }
            }
            public static bool Patterns(object? o, int i, (int, string?) t) => o is (int and > 1) or string { Length: 2 } || i is (1 or 2) or (3 or 4) || i is not (> 5 and < 9) || t is (1, null) or (_, "a") || (o is string s && s.Length > 1) || !(o is int n && n > 1);
            public static bool Declares(object? o, string t) => (o is string a && int.TryParse(a, out int n) && n > 1) || (int.TryParse(t, out var m) || m > 2);
            public static unsafe int Pointers(int* p, int n) => *p + *(p + n);
            public static int Loop(int n) { int s = 0; do { if (n == 3) break; if (n == 4) { n--; continue; } s += n; } while (n-- > 0); while (true) { if (s > 9) break; s++; } return s; }
            public static int Coalesce(int? a, int b, string? c) => (a ?? b) + (c ?? "x").Length;
            public static int[,] Grid(int a) => new int[,] { { a, 1 } };
            public static bool Ternary(int a) => a > 1 ? a < 5 : a switch { 0 => a == 0, _ => false };
            public static ref int Ref(int[] a) => ref a[0];
            public static Span<byte> Bytes() => "ab"u8.ToArray();
            public static object Box(int a) => (object)(a + 1) ?? a;
            public static T? Generic<T>(T a) where T : class => a ?? null;
        }
        """,
        [""], ["*"],
        """
        return.default: a[0] => default(int)
        constant.zero-to-one: 0 => 1
        return.default: a[0] => default(int)
        constant.zero-to-one: 0 => 1
        return.empty-string: pattern => ""
        return.empty-string: a + b => ""
        property.algebra.swap-operands: a + b => b + a
        return.default: a.First() + Enumerable.Min(a) => default(int)
        arith.plus-to-minus: a.First() + Enumerable.Min(a) => a.First() - Enumerable.Min(a)
        return.empty-string: new Regex("a+").Pattern => ""
        string.to-empty: "a+" => ""
        return.default: MidpointRounding.ToEven => default(global::Own.MidpointRounding)
        property.specification.wrong-state: MidpointRounding.ToEven => MidpointRounding.ToZero
        return.default: size => default(int)
        arith.plus-to-minus: s.Length + 1 => s.Length - 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        arith.plus-to-minus: a + 1 => a - 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        arith.plus-to-minus: x + 1 => x - 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        arith.minus-to-plus: a - 1 => a + 1
        property.algebra.swap-operands: a - 1 => 1 - a
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        constant.to-zero: 3 => 0
        constant.increment: 3 => 4
        constant.negate: 3 => -3
        block.remove: { _handler += value; } => { }
        statement.remove-expression: _handler += value; => { }
        assign.add-to-sub: _handler += value => _handler -= value
        return.default: _n + i => default(int)
        arith.plus-to-minus: _n + i => _n - i
        return.default: _n - s.Length => default(int)
        arith.minus-to-plus: _n - s.Length => _n + s.Length
        property.algebra.swap-operands: _n - s.Length => s.Length - _n
        arith.plus-to-minus: value + 1 => value - 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        return.default: _f(_n) => default(int)
        exception.to-base: new InvalidOperationException("no") => new global::System.Exception("no")
        string.to-empty: "no" => ""
        block.remove: { if (a > 0) { Fail(); } return a; } => { return default!; }
        conditional.to-true: a > 0 => true
        conditional.to-false: a > 0 => false
        conditional.negate: a > 0 => !(a > 0)
        rel.gt-to-ge: a > 0 => a >= 0
        rel.gt-to-le: a > 0 => a <= 0
        rel.gt-to-lt: a > 0 => a < 0
        rel.gt-to-eq: a > 0 => a == 0
        rel.gt-to-ne: a > 0 => a != 0
        constant.zero-to-one: 0 => 1
        return.default: a => default(int)
        block.remove: { other?._n = 5; other?._n += 2; other!._n++; --_n; ++_n; _n--; } => { }
        property.metamorphic.swap-statements: { other?._n = 5; other?._n += 2; other!._n++; --_n; ++_n; _n--; } => { other?._n = 5; other?._n += 2; --_n; other!._n++; ++_n; _n--; }
        statement.remove-expression: other?._n = 5; => { }
        constant.to-zero: 5 => 0
        constant.increment: 5 => 6
        constant.negate: 5 => -5
        statement.remove-expression: other?._n += 2; => { }
        constant.to-zero: 2 => 0
        constant.increment: 2 => 3
        constant.negate: 2 => -2
        statement.remove-expression: other!._n++; => { }
        unary.postinc-to-postdec: other!._n++ => other!._n--
        statement.remove-expression: --_n; => { }
        unary.predec-to-preinc: --_n => ++_n
        statement.remove-expression: ++_n; => { }
        unary.preinc-to-predec: ++_n => --_n
        statement.remove-expression: _n--; => { }
        unary.postdec-to-postinc: _n-- => _n++
        return.default: await t => default(int)
        return.empty-string: n + k => ""
        return.empty-string: Name("x", 2) + Name("y") + nameof(Leaf) => ""
        property.algebra.swap-operands: Name("x", 2) + Name("y") + nameof(Leaf) => nameof(Leaf) + (Name("x", 2) + Name("y"))
        property.algebra.swap-operands: Name("x", 2) + Name("y") => Name("y") + Name("x", 2)
        argument.remove-optional: Name("x", 2) => Name("x")
        string.to-empty: "x" => ""
        constant.to-zero: 2 => 0
        constant.increment: 2 => 3
        constant.negate: 2 => -2
        string.to-empty: "y" => ""
        block.remove: { const int K = 1 + 2; if (a > K) goto end; a++; switch (a) { case 1: goto case 2; case 2: a--; break; case > 5: goto default; default: return 0; } end: return a; } => { return default!; }
        conditional.to-true: a > K => true
        conditional.to-false: a > K => false
        conditional.negate: a > K => !(a > K)
        rel.gt-to-ge: a > K => a >= K
        rel.gt-to-le: a > K => a <= K
        rel.gt-to-lt: a > K => a < K
        rel.gt-to-eq: a > K => a == K
        rel.gt-to-ne: a > K => a != K
        statement.remove-goto: goto end; => { }
        statement.remove-expression: a++; => { }
        unary.postinc-to-postdec: a++ => a--
        pattern.gt-to-ge: switch (a) { case 1: goto case 2; case 2: a--; break; case > 5: goto default; default: return 0; } => switch (a) { case 1: goto case 2; case 2: a--; break; case >= 5: goto default; default: return 0; }
        pattern.gt-to-le: switch (a) { case 1: goto case 2; case 2: a--; break; case > 5: goto default; default: return 0; } => switch (a) { case 1: goto case 2; case 2: a--; break; case <= 5: goto default; default: return 0; }
        statement.remove-expression: a--; => { }
        unary.postdec-to-postinc: a-- => a++
        constant.zero-to-one: 0 => 1
        return.default: a => default(int)
        block.remove: { foreach (int x in a) { if (x == 0) { yield break; } else if (x == 1) { yield return 1; continue; } try { if (x < 0) { yield break; } } finally { Goto(x); } yield return x; } } => { yield break; }
        block.remove: { if (x == 0) { yield break; } else if (x == 1) { yield return 1; continue; } try { if (x < 0) { yield break; } } finally { Goto(x); } yield return x; } => { }
        conditional.to-true: x == 0 => true
        conditional.to-false: x == 0 => false
        conditional.negate: x == 0 => !(x == 0)
        eq.eq-to-ne: x == 0 => x != 0
        eq.eq-to-lt: x == 0 => x < 0
        eq.eq-to-le: x == 0 => x <= 0
        eq.eq-to-gt: x == 0 => x > 0
        eq.eq-to-ge: x == 0 => x >= 0
        constant.zero-to-one: 0 => 1
        statement.remove-yield-break: yield break; => { }
        conditional.to-true: x == 1 => true
        conditional.to-false: x == 1 => false
        conditional.negate: x == 1 => !(x == 1)
        eq.eq-to-ne: x == 1 => x != 1
        eq.eq-to-lt: x == 1 => x < 1
        eq.eq-to-le: x == 1 => x <= 1
        eq.eq-to-gt: x == 1 => x > 1
        eq.eq-to-ge: x == 1 => x >= 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        block.remove: { yield return 1; continue; } => { }
        statement.remove-yield-return: yield return 1; => { }
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        statement.continue-to-break: continue; => break;
        statement.remove-continue: continue; => { }
        block.remove: { if (x < 0) { yield break; } } => { }
        conditional.to-true: x < 0 => true
        conditional.to-false: x < 0 => false
        conditional.negate: x < 0 => !(x < 0)
        rel.lt-to-le: x < 0 => x <= 0
        rel.lt-to-ge: x < 0 => x >= 0
        rel.lt-to-gt: x < 0 => x > 0
        rel.lt-to-eq: x < 0 => x == 0
        rel.lt-to-ne: x < 0 => x != 0
        constant.zero-to-one: 0 => 1
        statement.remove-yield-break: yield break; => { }
        statement.remove-expression: Goto(x); => { }
        statement.remove-yield-return: yield return x; => { }
        block.remove: { try { return int.Parse(s); } catch (FormatException) when (s.Length > 1) { throw; } catch (Exception e) { throw new ArgumentException("bad", e); } finally { lock (s) { Goto(1); } } } => { return default!; }
        return.default: int.Parse(s) => default(int)
        rel.gt-to-ge: s.Length > 1 => s.Length >= 1
        rel.gt-to-le: s.Length > 1 => s.Length <= 1
        rel.gt-to-lt: s.Length > 1 => s.Length < 1
        rel.gt-to-eq: s.Length > 1 => s.Length == 1
        rel.gt-to-ne: s.Length > 1 => s.Length != 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        exception.to-base: new ArgumentException("bad", e) => new global::System.Exception("bad")
        string.to-empty: "bad" => ""
        block.remove: { lock (s) { Goto(1); } } => { }
        property.parallel.remove-lock: lock (s) { Goto(1); } => using (global::MutateNet.Runtime.PropertyMutants.Unlock(s)) { Goto(1); }
        statement.remove-expression: Goto(1); => { }
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        logic.or-to-and: o is (int and > 1) or string { Length: 2 } || i is (1 or 2) or (3 or 4) || i is not (> 5 and < 9) || t is (1, null) or (_, "a") => o is (int and > 1) or string { Length: 2 } || i is (1 or 2) or (3 or 4) || i is not (> 5 and < 9) && t is (1, null) or (_, "a")
        logic.or-to-and: o is (int and > 1) or string { Length: 2 } || i is (1 or 2) or (3 or 4) || i is not (> 5 and < 9) => o is (int and > 1) or string { Length: 2 } || i is (1 or 2) or (3 or 4) && i is not (> 5 and < 9)
        logic.or-to-and: o is (int and > 1) or string { Length: 2 } || i is (1 or 2) or (3 or 4) => o is (int and > 1) or string { Length: 2 } && i is (1 or 2) or (3 or 4)
        pattern.negate: o is (int and > 1) or string { Length: 2 } => o is not ((int and > 1) or string { Length: 2 })
        pattern.and-to-or: o is (int and > 1) or string { Length: 2 } => o is (int or > 1) or string { Length: 2 }
        pattern.gt-to-ge: o is (int and > 1) or string { Length: 2 } => o is (int and >= 1) or string { Length: 2 }
        pattern.gt-to-le: o is (int and > 1) or string { Length: 2 } => o is (int and <= 1) or string { Length: 2 }
        pattern.negate: i is (1 or 2) or (3 or 4) => i is not ((1 or 2) or (3 or 4))
        pattern.or-to-and: i is (1 or 2) or (3 or 4) => i is (1 and 2) or (3 or 4)
        pattern.or-to-and: i is (1 or 2) or (3 or 4) => i is (1 or 2) or (3 and 4)
        pattern.remove-not: i is not (> 5 and < 9) => i is> 5 and < 9
        pattern.and-to-or: i is not (> 5 and < 9) => i is not (> 5 or < 9) [CS8518]
        pattern.gt-to-ge: i is not (> 5 and < 9) => i is not (>= 5 and < 9)
        pattern.gt-to-le: i is not (> 5 and < 9) => i is not (<= 5 and < 9)
        pattern.lt-to-le: i is not (> 5 and < 9) => i is not (> 5 and <= 9)
        pattern.lt-to-ge: i is not (> 5 and < 9) => i is not (> 5 and >= 9)
        string.to-empty: "a" => ""
        pattern.negate: t is (1, null) or (_, "a") => t is not ((1, null) or (_, "a"))
        pattern.or-to-and: t is (1, null) or (_, "a") => t is (1, null) and (_, "a") [CS8518]
        rel.gt-to-ge: s.Length > 1 => s.Length >= 1
        rel.gt-to-le: s.Length > 1 => s.Length <= 1
        rel.gt-to-lt: s.Length > 1 => s.Length < 1
        rel.gt-to-eq: s.Length > 1 => s.Length == 1
        rel.gt-to-ne: s.Length > 1 => s.Length != 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        rel.gt-to-ge: n > 1 => n >= 1
        rel.gt-to-le: n > 1 => n <= 1
        rel.gt-to-lt: n > 1 => n < 1
        rel.gt-to-eq: n > 1 => n == 1
        rel.gt-to-ne: n > 1 => n != 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        rel.gt-to-ge: n > 1 => n >= 1
        rel.gt-to-le: n > 1 => n <= 1
        rel.gt-to-lt: n > 1 => n < 1
        rel.gt-to-eq: n > 1 => n == 1
        rel.gt-to-ne: n > 1 => n != 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        logic.or-to-and: int.TryParse(t, out var m) || m > 2 => int.TryParse(t, out var m) && m > 2
        rel.gt-to-ge: m > 2 => m >= 2
        rel.gt-to-le: m > 2 => m <= 2
        rel.gt-to-lt: m > 2 => m < 2
        rel.gt-to-eq: m > 2 => m == 2
        rel.gt-to-ne: m > 2 => m != 2
        constant.to-zero: 2 => 0
        constant.increment: 2 => 3
        constant.negate: 2 => -2
        return.default: *p + *(p + n) => default(int)
        arith.plus-to-minus: *p + *(p + n) => *p - *(p + n)
        arith.plus-to-minus: p + n => p - n
        block.remove: { int s = 0; do { if (n == 3) break; if (n == 4) { n--; continue; } s += n; } while (n-- > 0); while (true) { if (s > 9) break; s++; } return s; } => { return default!; }
        property.performance.slow-down: { int s = 0; do { if (n == 3) break; if (n == 4) { n--; continue; } s += n; } while (n-- > 0); while (true) { if (s > 9) break; s++; } return s; } => { using (global::MutateNet.Runtime.PropertyMutants.Slow()) { int s = 0; do { if (n == 3) break; if (n == 4) { n--; continue; } s += n; } while (n-- > 0); while (true) { if (s > 9) break; s++; } return s; } }
        constant.zero-to-one: 0 => 1
        conditional.to-true: n-- > 0 => true
        conditional.to-false: n-- > 0 => false
        conditional.negate: n-- > 0 => !(n-- > 0)
        block.remove: { if (n == 3) break; if (n == 4) { n--; continue; } s += n; } => { }
        conditional.to-true: n == 3 => true
        conditional.to-false: n == 3 => false
        conditional.negate: n == 3 => !(n == 3)
        eq.eq-to-ne: n == 3 => n != 3
        eq.eq-to-lt: n == 3 => n < 3
        eq.eq-to-le: n == 3 => n <= 3
        eq.eq-to-gt: n == 3 => n > 3
        eq.eq-to-ge: n == 3 => n >= 3
        constant.to-zero: 3 => 0
        constant.increment: 3 => 4
        constant.negate: 3 => -3
        statement.break-to-continue: break; => continue;
        statement.remove-break: break; => { }
        conditional.to-true: n == 4 => true
        conditional.to-false: n == 4 => false
        conditional.negate: n == 4 => !(n == 4)
        eq.eq-to-ne: n == 4 => n != 4
        eq.eq-to-lt: n == 4 => n < 4
        eq.eq-to-le: n == 4 => n <= 4
        eq.eq-to-gt: n == 4 => n > 4
        eq.eq-to-ge: n == 4 => n >= 4
        constant.to-zero: 4 => 0
        constant.increment: 4 => 5
        constant.negate: 4 => -4
        block.remove: { n--; continue; } => { }
        statement.remove-expression: n--; => { }
        unary.postdec-to-postinc: n-- => n++
        statement.continue-to-break: continue; => break;
        statement.remove-continue: continue; => { }
        statement.remove-expression: s += n; => { }
        assign.add-to-sub: s += n => s -= n
        rel.gt-to-ge: n-- > 0 => n-- >= 0
        rel.gt-to-le: n-- > 0 => n-- <= 0
        rel.gt-to-lt: n-- > 0 => n-- < 0
        rel.gt-to-eq: n-- > 0 => n-- == 0
        rel.gt-to-ne: n-- > 0 => n-- != 0
        unary.postdec-to-postinc: n-- => n++
        constant.zero-to-one: 0 => 1
        block.remove: { if (s > 9) break; s++; } => { }
        conditional.to-true: s > 9 => true
        conditional.to-false: s > 9 => false
        conditional.negate: s > 9 => !(s > 9)
        rel.gt-to-ge: s > 9 => s >= 9
        rel.gt-to-le: s > 9 => s <= 9
        rel.gt-to-lt: s > 9 => s < 9
        rel.gt-to-eq: s > 9 => s == 9
        rel.gt-to-ne: s > 9 => s != 9
        constant.to-zero: 9 => 0
        constant.increment: 9 => 10
        constant.negate: 9 => -9
        statement.break-to-continue: break; => continue;
        statement.remove-break: break; => { }
        statement.remove-expression: s++; => { }
        unary.postinc-to-postdec: s++ => s--
        return.default: s => default(int)
        return.default: (a ?? b) + (c ?? "x").Length => default(int)
        arith.plus-to-minus: (a ?? b) + (c ?? "x").Length => (a ?? b) - (c ?? "x").Length
        null.coalesce-right: a ?? b => b
        null.coalesce-left: c ?? "x" => c
        null.coalesce-right: c ?? "x" => "x"
        null.coalesce-swap: c ?? "x" => "x" ?? c
        string.to-empty: "x" => ""
        initializer.array-to-empty: new int[,] { { a, 1 } } => new int[, ] { }
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        return.default: a > 1 ? a < 5 : a switch { 0 => a == 0, _ => false } => default(bool)
        conditional.to-true: a > 1 => true
        conditional.to-false: a > 1 => false
        conditional.negate: a > 1 => !(a > 1)
        rel.gt-to-ge: a > 1 => a >= 1
        rel.gt-to-le: a > 1 => a <= 1
        rel.gt-to-lt: a > 1 => a < 1
        rel.gt-to-eq: a > 1 => a == 1
        rel.gt-to-ne: a > 1 => a != 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        rel.lt-to-le: a < 5 => a <= 5
        rel.lt-to-ge: a < 5 => a >= 5
        rel.lt-to-gt: a < 5 => a > 5
        rel.lt-to-eq: a < 5 => a == 5
        rel.lt-to-ne: a < 5 => a != 5
        constant.to-zero: 5 => 0
        constant.increment: 5 => 6
        constant.negate: 5 => -5
        switch.remove-arm: a switch { 0 => a == 0, _ => false } => a switch { _ => false }
        eq.eq-to-ne: a == 0 => a != 0
        eq.eq-to-lt: a == 0 => a < 0
        eq.eq-to-le: a == 0 => a <= 0
        eq.eq-to-gt: a == 0 => a > 0
        eq.eq-to-ge: a == 0 => a >= 0
        constant.zero-to-one: 0 => 1
        bool.false-to-true: false => true
        constant.zero-to-one: 0 => 1
        return.empty-collection: "ab"u8.ToArray() => global::System.Array.Empty<byte>()
        null.coalesce-left: (object)(a + 1) ?? a => (object)(a + 1)
        arith.plus-to-minus: a + 1 => a - 1
        constant.to-zero: 1 => 0
        constant.increment: 1 => 2
        constant.negate: 1 => -1
        return.default: a ?? null => default(T? )
        """);

    [Fact]
    public void Mutants_that_compile_alone_but_not_together() => MutantList.Check(
        // "true" and the emptied block each leave v assigned at the end; both in one program do not. The later one goes.
        """
        public static class C
        {
            public static int M(string s)
            {
                int v;
                if (!int.TryParse(s, out v)) { return 1; }
                return v;
            }

            public static void P(string s)
            {
                int v;
                if (!int.TryParse(s, out v)) { return; }
                System.Console.WriteLine(v);
            }
        }
        """,
        ["conditional.", "block.", "logic.", "statement."], [],
        """
        block.remove: { int v; if (!int.TryParse(s, out v)) { return 1; } return v; } => { return default!; }
        conditional.to-true: !int.TryParse(s, out v) => true
        conditional.to-false: !int.TryParse(s, out v) => false [CS0165]
        logic.remove-not: !int.TryParse(s, out v) => int.TryParse(s, out v)
        block.remove: { return 1; } => { } [CS0165]
        block.remove: { int v; if (!int.TryParse(s, out v)) { return; } System.Console.WriteLine(v); } => { }
        conditional.to-true: !int.TryParse(s, out v) => true
        conditional.to-false: !int.TryParse(s, out v) => false [CS0165]
        logic.remove-not: !int.TryParse(s, out v) => int.TryParse(s, out v)
        statement.remove-return: return; => { } [CS0165]
        statement.remove-void-call: System.Console.WriteLine(v); => { }
        """);
}

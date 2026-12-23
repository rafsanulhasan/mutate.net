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
}

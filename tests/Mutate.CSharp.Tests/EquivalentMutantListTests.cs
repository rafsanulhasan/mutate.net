namespace MutateNet.CSharp.Tests;

/// <summary>Every mutant the equivalent-mutant filters drop, with its line, from sources that also hold near misses they must keep.</summary>
public sealed class EquivalentMutantListTests
{
    [Fact]
    public void Operators_with_neutral_constants_and_boundaries_out_of_reach() => MutantList.CheckEquivalent(
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        public record struct Money(int Cents)
        {
            public static Money operator +(Money m, int k) => m;
            public static Money operator -(Money m, int k) => m;
            public static Money operator <<(Money m, int k) => m;
            public static Money operator >>(Money m, int k) => m;
            public static bool operator <(Money m, long k) => true;
            public static bool operator <=(Money m, long k) => true;
            public static bool operator >(Money m, long k) => true;
            public static bool operator >=(Money m, long k) => true;
        }
        public static class C
        {
            public static object[] Identities(sbyte sb, byte b, short s, ushort us, char c, int i, uint u, long l, ulong ul, float f, double d, decimal m, nint n, Money money, bool x) =>
            [
                i * 1, i / 1, i + 0, i - 0, u * 1U, u + 0U, l * 1L, l - 0L, ul * 1UL, ul + 0UL, f * 1F, f / 1F, d * 1.0, d / 1, f + 0F, d - 0.0, m * 1M, m / 1M, m + 0M, n * 1, n + 0,
                i * 2, i / 2, i + 1, i - 1, 1 * i, 0 + i, i * i, i % 1, f * 1.5F, d * 1.5, money + 0, i * (2 - 1), b * 1, "a" + 0, c + 0, i * 'a', i + '\0',
            ];

            public static object[] Shifts(int i, uint u, long l, ulong ul, nint n, Money money, byte b, int k) =>
            [
                i << 0, i >> 32, i >>> 64, i << 1, i >> 31, i << 33, u << 0, u >> 32, u << 16, l << 0, l >> 64, l << 32, l >>> 1, ul >> 128, ul << 63, n << 0, money << 0, b << 0, i << k, i << -32,
            ];

            public static bool[] Boundaries(sbyte sb, byte b, short s, ushort us, char c, int i, uint u, long l, ulong ul, float f, double d, decimal m, Money money, nint n) =>
            [
                sb < 128, sb < 127, sb > -129, sb > -128, b < 256, b <= 255, b > -1, b >= 0, s < 32768, s < 32767, s > -32769, s >= -32768, us < 65536, us < 65535, us > -1, us > 0,
                c < 65536, c < 65535, c > -1, c > 0, i < 2147483648L, i < 2147483647L, i > -2147483649L, i > -2147483648L, u < 4294967296L, u < 4294967295L, u > -1, u > 0,
                l < 9223372036854775807L, l > 1, ul < 18446744073709551615UL, ul > 0, f < 1e30, d < 300, m < 1M, 300 > b, 255 > b, -1 < b, b < 300.0, b < 300M, money < 300, i < i, 1 < 2, n < 9223372036854775807L, b < 300U, b < 'Ā', s < (ushort)40000,
                300 > (byte)2, l > -9223372036854775808L, l >= long.MaxValue,
            ];
        }
        """,
        """
        19 arithmetic-identity arith.mul-to-div: i * 1 => i / 1
        19 arithmetic-identity arith.div-to-mul: i / 1 => i * 1
        19 arithmetic-identity arith.plus-to-minus: i + 0 => i - 0
        19 arithmetic-identity arith.minus-to-plus: i - 0 => i + 0
        19 arithmetic-identity arith.mul-to-div: u * 1U => u / 1U
        19 arithmetic-identity arith.plus-to-minus: u + 0U => u - 0U
        19 arithmetic-identity arith.mul-to-div: l * 1L => l / 1L
        19 arithmetic-identity arith.minus-to-plus: l - 0L => l + 0L
        19 arithmetic-identity arith.mul-to-div: ul * 1UL => ul / 1UL
        19 arithmetic-identity arith.plus-to-minus: ul + 0UL => ul - 0UL
        19 arithmetic-identity arith.mul-to-div: f * 1F => f / 1F
        19 arithmetic-identity arith.div-to-mul: f / 1F => f * 1F
        19 arithmetic-identity arith.mul-to-div: d * 1.0 => d / 1.0
        19 arithmetic-identity arith.div-to-mul: d / 1 => d * 1
        20 arithmetic-identity arith.mul-to-div: i * (2 - 1) => i / (2 - 1)
        20 arithmetic-identity arith.mul-to-div: b * 1 => b / 1
        20 arithmetic-identity arith.plus-to-minus: c + 0 => c - 0
        20 arithmetic-identity arith.plus-to-minus: i + '\0' => i - '\0'
        25 shift-by-zero bit.shl-to-shr: i << 0 => i >> 0
        25 shift-by-zero bit.shl-to-ushr: i << 0 => i >>> 0
        25 shift-by-zero bit.shr-to-shl: i >> 32 => i << 32
        25 shift-by-zero bit.shr-to-ushr: i >> 32 => i >>> 32
        25 shift-by-zero bit.ushr-to-shl: i >>> 64 => i << 64
        25 shift-by-zero bit.ushr-to-shr: i >>> 64 => i >> 64
        25 shift-by-zero bit.shl-to-shr: u << 0 => u >> 0
        25 shift-by-zero bit.shl-to-ushr: u << 0 => u >>> 0
        25 shift-by-zero bit.shr-to-shl: u >> 32 => u << 32
        25 shift-by-zero bit.shr-to-ushr: u >> 32 => u >>> 32
        25 shift-by-zero bit.shl-to-shr: l << 0 => l >> 0
        25 shift-by-zero bit.shl-to-ushr: l << 0 => l >>> 0
        25 shift-by-zero bit.shr-to-shl: l >> 64 => l << 64
        25 shift-by-zero bit.shr-to-ushr: l >> 64 => l >>> 64
        25 shift-by-zero bit.shr-to-shl: ul >> 128 => ul << 128
        25 shift-by-zero bit.shr-to-ushr: ul >> 128 => ul >>> 128
        25 shift-by-zero bit.shl-to-shr: b << 0 => b >> 0
        25 shift-by-zero bit.shl-to-ushr: b << 0 => b >>> 0
        25 shift-by-zero bit.shl-to-shr: i << -32 => i >> -32
        25 shift-by-zero bit.shl-to-ushr: i << -32 => i >>> -32
        30 unreachable-boundary rel.lt-to-le: sb < 128 => sb <= 128
        30 unreachable-boundary rel.gt-to-ge: sb > -129 => sb >= -129
        30 unreachable-boundary rel.lt-to-le: b < 256 => b <= 256
        30 unreachable-boundary rel.gt-to-ge: b > -1 => b >= -1
        30 unreachable-boundary rel.lt-to-le: s < 32768 => s <= 32768
        30 unreachable-boundary rel.gt-to-ge: s > -32769 => s >= -32769
        30 unreachable-boundary rel.lt-to-le: us < 65536 => us <= 65536
        30 unreachable-boundary rel.gt-to-ge: us > -1 => us >= -1
        31 unreachable-boundary rel.lt-to-le: c < 65536 => c <= 65536
        31 unreachable-boundary rel.gt-to-ge: c > -1 => c >= -1
        31 unreachable-boundary rel.lt-to-le: i < 2147483648L => i <= 2147483648L
        31 unreachable-boundary rel.gt-to-ge: i > -2147483649L => i >= -2147483649L
        31 unreachable-boundary rel.lt-to-le: u < 4294967296L => u <= 4294967296L
        31 unreachable-boundary rel.gt-to-ge: u > -1 => u >= -1
        32 unreachable-boundary rel.gt-to-ge: 300 > b => 300 >= b
        32 unreachable-boundary rel.lt-to-le: -1 < b => -1 <= b
        32 constant-value rel.lt-to-le: 1 < 2 => 1 <= 2
        32 unreachable-boundary rel.lt-to-le: b < 300U => b <= 300U
        32 unreachable-boundary rel.lt-to-le: b < 'Ā' => b <= 'Ā'
        32 unreachable-boundary rel.lt-to-le: s < (ushort)40000 => s <= (ushort)40000
        33 constant-value rel.gt-to-ge: 300 > (byte)2 => 300 >= (byte)2
        """);

    [Fact]
    public void Calls_whose_swap_changes_nothing() => MutantList.CheckEquivalent(
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        public enum Color { Red }
        public static class C
        {
            public static object?[] Nulls(string? a, string b, int? n) => [a ?? null, a ?? (null), a ?? b, n ?? null, a ?? default];

            public static object[] Cases(string s) =>
                ["1-2".ToUpper(), "1-2".ToLower(), "1-2".ToUpperInvariant(), "1-2".ToLowerInvariant(), "1a".ToUpper(), "1Z".ToLower(), "é".ToUpper(), "".ToUpper(), s.ToUpper(), ("1" + "2").ToLower(), "\u007f@[`{".ToLower()];

            public static object[] Trims(string s) =>
                ["  ".Trim(), "a".Trim(), "a".TrimStart(), "a ".TrimStart(), " a".TrimEnd(), " a ".TrimEnd(), "a b".TrimEnd(), "x".Trim('x'), "x".TrimStart('x'), s.Trim(), s.TrimStart(), "".Trim()];

            public static object[] Rounding(double d, int i, long l, float f, decimal m, byte b) =>
                [Math.Floor((double)i), Math.Ceiling((double)i), Math.Floor(d), Math.Floor((decimal)l), Math.Floor((double)(float)b), Math.Floor((double)f), MathF.Floor((float)i), MathF.Ceiling(f), Math.Floor(((double)(i))), Math.Floor((double)(int)d), MathF.Floor(i), Math.Floor((double)i + 0.5)];

            public static object[] Single(int a, int b, int[] xs, List<int> list) =>
            [
                new[] { a }.First(), new[] { a }.Last(), new[] { a }.FirstOrDefault(), new[] { a }.LastOrDefault(), new[] { a }.Min(x => x), new[] { a }.Max(x => x), new[] { a }.MinBy(x => x), new[] { a }.MaxBy(x => x),
                new[] { a }.OrderBy(x => x), new[] { a }.OrderByDescending(x => x), new[] { a }.Order(), new[] { a }.OrderDescending(), new int[] { a }.First(), new int[] { a, b }.First(), new int[1].First(), (new[] { a }).First(),
                new[] { a, b }.First(), new[] { a }.Skip(1), new[] { a }.Any(x => x > 0), new List<int> { a }.First(), xs.First(), new[] { a }.First(x => x > 0), new int[][] { xs }.First(), Enumerable.First(new[] { a }), new[] { a }.Single(), new[] { a }.AsQueryable().First(),
                ((IEnumerable<int>)[a]).First(),
                Enumerable.OrderBy(xs, x => x).Count(),
            ];

            public static object[] Ordered(int[] xs, List<string> s, List<object> o, List<Color> colors, List<int?> maybe, List<object?> no, IQueryable<int> q, Item[] items) =>
            [
                xs.OrderBy(x => x).Count(), xs.OrderBy(x => x).LongCount(), xs.OrderBy(x => x).Any(), xs.OrderByDescending(x => x).Count(), xs.Order().Count(), xs.OrderDescending().Any(), s.OrderBy(x => x.Length).Count(), s.OrderBy(x => x).Count(),
                o.OrderBy(x => x).Count(), colors.OrderBy(x => x).Count(), maybe.OrderBy(x => x).Any(), xs.OrderBy(x => x).Sum(), xs.OrderBy(x => x).Count(x => x > 1), xs.OrderBy(x => x).ToList().Count, xs.OrderBy(x => x, null).Count(), xs.Order(null).Count(),
                q.OrderBy(x => x).Count(), items.OrderBy(x => x.Date).Any(), items.OrderBy(x => x.Id).Any(), items.OrderBy(x => x.Flag).Any(), items.OrderBy(x => x.Letter).Any(), items.OrderBy(x => x.Price).Any(), items.OrderBy(x => x.Small).Any(), items.OrderBy(x => x.Real).Any(),
                items.OrderBy(x => x.S1).Any(), items.OrderBy(x => x.S2).Any(), items.OrderBy(x => x.S3).Any(), items.OrderBy(x => x.S4).Any(), items.OrderBy(x => x.S5).Any(), items.OrderBy(x => x.S6).Any(), items.OrderBy(x => x.S7).Any(), xs.Skip(1).Count(),
            ];
        }
        public record Item(DateTime Date, Guid Id, bool Flag, char Letter, decimal Price, sbyte Small, double Real, byte S1, short S2, ushort S3, uint S4, long S5, ulong S6, float S7);
        """,
        """
        7 coalesce-null null.coalesce-left: a ?? null => a
        7 coalesce-null null.coalesce-left: a ?? (null) => a
        7 coalesce-null null.coalesce-left: n ?? null => n
        10 case-swap-no-letters string.toupper-to-tolower: "1-2".ToUpper() => "1-2".ToLower()
        10 case-swap-no-letters string.tolower-to-toupper: "1-2".ToLower() => "1-2".ToUpper()
        10 case-swap-no-letters string.toupperinvariant-to-tolowerinvariant: "1-2".ToUpperInvariant() => "1-2".ToLowerInvariant()
        10 case-swap-no-letters string.tolowerinvariant-to-toupperinvariant: "1-2".ToLowerInvariant() => "1-2".ToUpperInvariant()
        10 case-swap-no-letters string.toupper-to-tolower: "".ToUpper() => "".ToLower()
        10 case-swap-no-letters string.tolower-to-toupper: ("1" + "2").ToLower() => ("1" + "2").ToUpper()
        10 case-swap-no-letters string.tolower-to-toupper: "\u007f@[`{".ToLower() => "\u007f@[`{".ToUpper()
        13 trim-constant string.trim-to-empty: " ".Trim() => ""
        13 trim-constant string.trimstart-to-trimend: "a".TrimStart() => "a".TrimEnd()
        13 trim-constant string.trimend-to-trimstart: "a b".TrimEnd() => "a b".TrimStart()
        13 trim-constant string.trim-to-empty: "".Trim() => ""
        16 round-integer math.floor-to-ceiling: Math.Floor((double)i) => Math.Ceiling((double)i)
        16 round-integer math.ceiling-to-floor: Math.Ceiling((double)i) => Math.Floor((double)i)
        16 round-integer math.floor-to-ceiling: Math.Floor((decimal)l) => Math.Ceiling((decimal)l)
        16 round-integer math.floor-to-ceiling: Math.Floor((double)(float)b) => Math.Ceiling((double)(float)b)
        16 round-integer math.floor-to-ceiling: MathF.Floor((float)i) => MathF.Ceiling((float)i)
        16 round-integer math.floor-to-ceiling: Math.Floor(((double)(i))) => Math.Ceiling(((double)(i)))
        16 round-integer math.floor-to-ceiling: Math.Floor((double)(int)d) => Math.Ceiling((double)(int)d)
        16 round-integer math.floor-to-ceiling: MathF.Floor(i) => MathF.Ceiling(i)
        20 single-element-linq linq.first-to-last: new[] { a }.First() => new[] { a }.Last()
        20 single-element-linq linq.last-to-first: new[] { a }.Last() => new[] { a }.First()
        20 single-element-linq linq.firstordefault-to-lastordefault: new[] { a }.FirstOrDefault() => new[] { a }.LastOrDefault()
        20 single-element-linq linq.lastordefault-to-firstordefault: new[] { a }.LastOrDefault() => new[] { a }.FirstOrDefault()
        20 single-element-linq linq.min-to-max: new[] { a }.Min(x => x) => new[] { a }.Max(x => x)
        20 single-element-linq linq.max-to-min: new[] { a }.Max(x => x) => new[] { a }.Min(x => x)
        20 single-element-linq linq.minby-to-maxby: new[] { a }.MinBy(x => x) => new[] { a }.MaxBy(x => x)
        20 single-element-linq linq.maxby-to-minby: new[] { a }.MaxBy(x => x) => new[] { a }.MinBy(x => x)
        21 single-element-linq linq.orderby-to-orderbydescending: new[] { a }.OrderBy(x => x) => new[] { a }.OrderByDescending(x => x)
        21 single-element-linq linq.orderbydescending-to-orderby: new[] { a }.OrderByDescending(x => x) => new[] { a }.OrderBy(x => x)
        21 single-element-linq linq.order-to-orderdescending: new[] { a }.Order() => new[] { a }.OrderDescending()
        21 single-element-linq linq.orderdescending-to-order: new[] { a }.OrderDescending() => new[] { a }.Order()
        21 single-element-linq linq.first-to-last: new int[] { a }.First() => new int[] { a }.Last()
        21 single-element-linq linq.first-to-last: (new[] { a }).First() => (new[] { a } ).Last()
        22 single-element-linq linq.first-to-last: new[] { a }.First(x => x > 0) => new[] { a }.Last(x => x > 0)
        24 order-then-count linq.orderby-to-orderbydescending: Enumerable.OrderBy(xs, x => x) => Enumerable.OrderByDescending(xs, x => x)
        29 order-then-count linq.orderby-to-orderbydescending: xs.OrderBy(x => x) => xs.OrderByDescending(x => x)
        29 order-then-count linq.orderby-to-orderbydescending: xs.OrderBy(x => x) => xs.OrderByDescending(x => x)
        29 order-then-count linq.orderby-to-orderbydescending: xs.OrderBy(x => x) => xs.OrderByDescending(x => x)
        29 order-then-count linq.orderbydescending-to-orderby: xs.OrderByDescending(x => x) => xs.OrderBy(x => x)
        29 order-then-count linq.order-to-orderdescending: xs.Order() => xs.OrderDescending()
        29 order-then-count linq.orderdescending-to-order: xs.OrderDescending() => xs.Order()
        29 order-then-count linq.orderby-to-orderbydescending: s.OrderBy(x => x.Length) => s.OrderByDescending(x => x.Length)
        29 order-then-count linq.orderby-to-orderbydescending: s.OrderBy(x => x) => s.OrderByDescending(x => x)
        30 order-then-count linq.orderby-to-orderbydescending: colors.OrderBy(x => x) => colors.OrderByDescending(x => x)
        30 order-then-count linq.orderby-to-orderbydescending: maybe.OrderBy(x => x) => maybe.OrderByDescending(x => x)
        31 order-then-count linq.orderby-to-orderbydescending: items.OrderBy(x => x.Date) => items.OrderByDescending(x => x.Date)
        31 order-then-count linq.orderby-to-orderbydescending: items.OrderBy(x => x.Flag) => items.OrderByDescending(x => x.Flag)
        31 order-then-count linq.orderby-to-orderbydescending: items.OrderBy(x => x.Letter) => items.OrderByDescending(x => x.Letter)
        31 order-then-count linq.orderby-to-orderbydescending: items.OrderBy(x => x.Price) => items.OrderByDescending(x => x.Price)
        31 order-then-count linq.orderby-to-orderbydescending: items.OrderBy(x => x.Small) => items.OrderByDescending(x => x.Small)
        31 order-then-count linq.orderby-to-orderbydescending: items.OrderBy(x => x.Real) => items.OrderByDescending(x => x.Real)
        32 order-then-count linq.orderby-to-orderbydescending: items.OrderBy(x => x.S1) => items.OrderByDescending(x => x.S1)
        32 order-then-count linq.orderby-to-orderbydescending: items.OrderBy(x => x.S2) => items.OrderByDescending(x => x.S2)
        32 order-then-count linq.orderby-to-orderbydescending: items.OrderBy(x => x.S3) => items.OrderByDescending(x => x.S3)
        32 order-then-count linq.orderby-to-orderbydescending: items.OrderBy(x => x.S4) => items.OrderByDescending(x => x.S4)
        32 order-then-count linq.orderby-to-orderbydescending: items.OrderBy(x => x.S5) => items.OrderByDescending(x => x.S5)
        32 order-then-count linq.orderby-to-orderbydescending: items.OrderBy(x => x.S6) => items.OrderByDescending(x => x.S6)
        32 order-then-count linq.orderby-to-orderbydescending: items.OrderBy(x => x.S7) => items.OrderByDescending(x => x.S7)
        """);

    [Fact]
    public void Jumps_to_where_control_goes_anyway() => MutantList.CheckEquivalent(
        """
        using System;
        using System.Collections.Generic;
        public class C
        {
            private int _n;
            public C(int a) { if (a > 0) { _n = 1; return; } }
            public int P { get => 1; set { if (value > 0) { _n = 1; return; } else { _n = 2; } } }
            public void If(int a) { if (a > 0) { _n = 1; return; } }
            public void Else(int a) { if (a > 0) { _n = 1; } else { _n = 2; return; } }
            public void ElseIf(int a) { if (a > 0) { _n = 1; } else if (a < 0) { _n = 2; return; } else { _n = 3; } }
            public void NoBlock(int a) { if (a > 0) return; }
            public void Deep(int a) { if (a > 0) { { if (a > 1) { _n = 1; return; } } } }
            public void NotLast(int a) { if (a > 0) { _n = 1; return; } _n = 2; }
            public void InnerNotLast(int a) { if (a > 0) { if (a > 1) { return; } _n = 2; } }
            public void InTry(int a) { try { if (a > 0) { _n = 1; return; } } finally { _n = 2; } }
            public void InUsing(int a) { using (new System.IO.MemoryStream()) { if (a > 0) { _n = 1; return; } } }
            public void InLoop(int a) { while (a > 0) { if (a > 1) { return; } } }
            public void Lambda() { Action<int> f = a => { if (a > 0) { _n = 1; return; } }; f(1); }
            public void Local() { L(1); void L(int a) { if (a > 0) { _n = 1; return; } } }
            public IEnumerable<int> Iterator(int a) { yield return 1; if (a > 0) { yield return 2; yield break; } }
            public IEnumerable<int> IteratorNotLast(int a) { if (a > 0) { yield break; } yield return 1; }
            public void While(int a) { while (a-- > 0) { if (a > 1) { _n = 1; continue; } } }
            public void DoWhile(int a) { do { if (a > 1) { _n = 1; continue; } } while (a-- > 0); }
            public void For(int a) { for (int i = 0; i < a; i++) { if (a > 1) { _n = 1; continue; } } }
            public void ForEach(int[] a) { foreach (int i in a) { if (i > 1) { _n = 1; continue; } } }
            public void ForEachPair((int, int)[] a) { foreach ((int i, int j) in a) { if (i > 1) { _n = j; continue; } } }
            public void ForEachNoBlock(int[] a) { foreach (int i in a) if (i > 1) { _n = 1; continue; } }
            public void ContinueNotLast(int[] a) { foreach (int i in a) { if (i > 1) { continue; } _n = i; } }
            public void PlainlyLast(int a) { while (a-- > 0) { _n = 1; continue; } return; } // not even proposed
            public void ContinueInSwitch(int[] a) { foreach (int i in a) { switch (i) { case 1: _n = 1; continue; } } }
        }
        """,
        """
        6 redundant-jump statement.remove-return: return; => { }
        7 redundant-jump statement.remove-return: return; => { }
        8 redundant-jump statement.remove-return: return; => { }
        9 redundant-jump statement.remove-return: return; => { }
        10 redundant-jump statement.remove-return: return; => { }
        11 redundant-jump statement.remove-return: return; => { }
        12 redundant-jump statement.remove-return: return; => { }
        18 redundant-jump statement.remove-return: return; => { }
        19 redundant-jump statement.remove-return: return; => { }
        20 redundant-jump statement.remove-yield-break: yield break; => { }
        22 redundant-jump statement.remove-continue: continue; => { }
        23 redundant-jump statement.remove-continue: continue; => { }
        24 redundant-jump statement.remove-continue: continue; => { }
        25 redundant-jump statement.remove-continue: continue; => { }
        26 redundant-jump statement.remove-continue: continue; => { }
        27 redundant-jump statement.remove-continue: continue; => { }
        """);

    [Fact]
    public void Constants() => MutantList.CheckEquivalent(
        """
        public static class C
        {
            private const string Text = "t";
            public static readonly bool Field = 1 < 2;
            public static bool Property { get; } = 3 > 2;
            public static bool Arrow => 4 > 3;
            public static object[] Values(int a) =>
            [
                -0, -0L, -0.0, -0F, -0M, -1, +0, 1 < 2, 1 < 1, 2 >= 1, !true, ~0, 1 + 0, 1.0 * 1, 2.5 * 1, 1.0M * 1M, 1.50M + 0.00M, 0.0 + 0.0, 0.0 * 1.0, "a" ?? "b", 0 & 0, 1 | 1, 3 & 3, 3 ^ 0, 5 % 1 == 0, a > 1 ? 0 : -0,
                true ? 1 : 2, 1 == 1 ? 1 : 2, (0F + 0F), 1F - 0F, 'a' + 0, null == null, Text, Text == "t",
            ];

            public static void Statements()
            {
                if (1 < 2) { System.Console.Write(1); }
                while (1 > 2) { System.Console.Write(2); }
                bool local = 5 > 4;
                System.Console.Write(local);
                System.Func<bool> f = () => 6 > 5;
                f();
                const int Seven = 7;
                System.Console.Write(Seven > 6);
                System.Func<int, bool> g = Eight => { const int Nine = 9; return Nine > Seven; };
                System.Console.Write(int.MinValue == -2147483648);
            }
        }
        """,
        """
        4 constant-value rel.lt-to-le: 1 < 2 => 1 <= 2
        5 constant-value rel.gt-to-ge: 3 > 2 => 3 >= 2
        6 constant-value rel.gt-to-ge: 4 > 3 => 4 >= 3
        9 constant-value unary.remove-negate: -0 => 0
        9 constant-value unary.remove-negate: -0L => 0L
        9 constant-value unary.plus-to-minus: +0 => -0
        9 constant-value rel.lt-to-le: 1 < 2 => 1 <= 2
        9 constant-value rel.ge-to-gt: 2 >= 1 => 2 > 1
        9 arithmetic-identity arith.plus-to-minus: 1 + 0 => 1 - 0
        9 arithmetic-identity arith.mul-to-div: 1.0 * 1 => 1.0 / 1
        9 arithmetic-identity arith.mul-to-div: 2.5 * 1 => 2.5 / 1
        9 constant-value arith.mul-to-div: 1.0M * 1M => 1.0M / 1M
        9 constant-value arith.plus-to-minus: 1.50M + 0.00M => 1.50M - 0.00M
        9 constant-value arith.plus-to-minus: 0.0 + 0.0 => 0.0 - 0.0
        9 arithmetic-identity arith.mul-to-div: 0.0 * 1.0 => 0.0 / 1.0
        9 constant-value bit.and-to-or: 0 & 0 => 0 | 0
        9 constant-value bit.or-to-and: 1 | 1 => 1 & 1
        9 constant-value bit.and-to-or: 3 & 3 => 3 | 3
        9 constant-value unary.remove-negate: -0 => 0
        10 constant-value conditional.to-true: 1 == 1 => true
        10 constant-value arith.plus-to-minus: 0F + 0F => 0F - 0F
        10 constant-value arith.minus-to-plus: 1F - 0F => 1F + 0F
        10 arithmetic-identity arith.plus-to-minus: 'a' + 0 => 'a' - 0
        15 constant-value conditional.to-true: 1 < 2 => true
        15 constant-value rel.lt-to-le: 1 < 2 => 1 <= 2
        16 constant-value conditional.to-false: 1 > 2 => false
        16 constant-value rel.gt-to-ge: 1 > 2 => 1 >= 2
        17 constant-value rel.gt-to-ge: 5 > 4 => 5 >= 4
        19 constant-value rel.gt-to-ge: 6 > 5 => 6 >= 5
        22 constant-value rel.gt-to-ge: Seven > 6 => Seven >= 6
        23 constant-value rel.gt-to-ge: Nine > Seven => Nine >= Seven
        """);
}

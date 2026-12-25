using Microsoft.CodeAnalysis;

namespace MutateNet.CSharp.Tests;

/// <summary>Every IL mutant, with its line, of each instruction the IL mutators handle and of the ones they leave alone.</summary>
public sealed class IlMutantListTests
{
    [Fact]
    public void Operators_that_take_the_place_of_a_division_or_a_shift() => MutantList.CheckIl(
        """
        public static class C
        {
            public static int Signed(int a, int b) => a / b;
            public static uint Unsigned(uint a, uint b) => a / b;
            public static int Rest(int a, int b) => a % b;
            public static uint UnsignedRest(uint a, uint b) => a % b;
            public static int Left(int a, int b) => a << b;
            public static int Right(int a, int b) => a >> b;
            public static uint UnsignedRight(uint a, int b) => a >> b;
            public static int Xor(int a, int b) => a ^ b;
            public static int And(int a, int b) => a & b;
        }
        """,
        OptimizationLevel.Release,
        """
        3 il.arith.div-to-mul: / → * (IL div → mul)
        4 il.arith.div-to-mul: / → * (IL div.un → mul)
        5 il.arith.rem-to-mul: % → * (IL rem → mul)
        6 il.arith.rem-to-mul: % → * (IL rem.un → mul)
        7 il.bitwise.shl-to-shr: << → >> (IL shl → shr)
        8 il.bitwise.shr-to-shl: >> → << (IL shr → shl)
        9 il.bitwise.shr-to-shl: >>> → << (IL shr.un → shl)
        10 il.bitwise.xor-to-and: ^ → & (IL xor → and)
        11 il.bitwise.and-to-or: & → | (IL and → or)
        """);

    [Fact]
    public void Operators_and_branches_of_optimized_code() => MutantList.CheckIl(
        """
        public static class C
        {
            public static int Checked(int a, int b) => checked((a + b) * (a - b));
            public static uint CheckedUnsigned(uint a, uint b) => checked((a + b) * (a - b));
            public static uint Unsigned(uint a, uint b) => a / b + a % b;
            public static uint UnsignedShift(uint a, int b) => a >> b;
            public static long LongShift(long a, int b) => a << b;
            public static int Masked(int a, int b) => (a & 31) + (b & 63);
            public static int ConstantShift(int a) => a << 3;
            public static int Bits(int a, int b) => (a | b) ^ (a & b);
            public static bool[] Compare(int a, int b) => new[] { a < b, a <= b, a > b, a >= b, a == b, a != b };
            public static bool[] CompareUnsigned(uint a, uint b) => new[] { a < b, a <= b, a > b, a >= b };
            public static bool[] CompareFloat(double a, double b) => new[] { a < b, a <= b, a > b, a >= b, a == b, a != b };
            public static bool[] CompareNull(object a, string b) => new[] { a == null, a != null, b is null, (object)b == a };
            public static bool Zero(int a) => a == 0;
            public static bool Not(bool a) => !a;
            public static int Branches(int a, int b)
            {
                if (a < b) return 1;
                if (a <= b) return 2;
                if (a > b) return 3;
                if (a >= b) return 4;
                if (a == b) return 5;
                if (a != b) return 6;
                return 7;
            }
            public static int BranchesUnsigned(uint a, uint b)
            {
                if (a < b) return 1;
                if (a <= b) return 2;
                if (a > b) return 3;
                if (a >= b) return 4;
                return 5;
            }
            public static int BranchOnValue(bool a, object b)
            {
                if (a) return 1;
                if (!a) return 2;
                while (b != null) b = null;
                return a ? 3 : 4;
            }
            public static int Signed(int a, int b) => a / b + a % b + (a >> b);
        }
        """,
        OptimizationLevel.Release,
        """
        3 il.arith.add-to-sub: + → - (IL add.ovf → sub.ovf)
        3 il.arith.sub-to-add: - → + (IL sub.ovf → add.ovf)
        3 il.arith.mul-to-div: * → / (IL mul.ovf → div)
        4 il.arith.add-to-sub: + → - (IL add.ovf.un → sub.ovf.un)
        4 il.arith.sub-to-add: - → + (IL sub.ovf.un → add.ovf.un)
        4 il.arith.mul-to-div: * → / (IL mul.ovf.un → div.un)
        5 il.arith.div-to-mul: / → * (IL div.un → mul)
        5 il.arith.rem-to-mul: % → * (IL rem.un → mul)
        5 il.arith.add-to-sub: + → - (IL add → sub)
        6 il.bitwise.shr-to-shl: >>> → << (IL shr.un → shl)
        7 il.bitwise.shl-to-shr: << → >> (IL shl → shr)
        8 il.number.increment: 31 → 32
        8 il.bitwise.and-to-or: & → | (IL and → or)
        8 il.number.increment: 63 → 64
        8 il.bitwise.and-to-or: & → | (IL and → or)
        8 il.arith.add-to-sub: + → - (IL add → sub)
        9 il.number.increment: 3 → 4
        9 il.bitwise.shl-to-shr: << → >> (IL shl → shr)
        10 il.bitwise.or-to-and: | → & (IL or → and)
        10 il.bitwise.and-to-or: & → | (IL and → or)
        10 il.bitwise.xor-to-and: ^ → & (IL xor → and)
        11 il.number.increment: 6 → 7
        11 il.number.increment: 0 → 1
        11 il.compare.lt-to-le: < → <= (IL clt → cgt; ldc.i4.0; ceq)
        11 il.compare.lt-to-ge: < → >= (IL clt → clt; ldc.i4.0; ceq)
        11 il.number.increment: 1 → 2
        11 il.compare.le-to-lt: <= → < (IL cgt; ldc.i4.0; ceq → clt)
        11 il.compare.le-to-gt: <= → > (IL cgt; ldc.i4.0; ceq → cgt)
        11 il.number.increment: 2 → 3
        11 il.compare.gt-to-ge: > → >= (IL cgt → clt; ldc.i4.0; ceq)
        11 il.compare.gt-to-le: > → <= (IL cgt → cgt; ldc.i4.0; ceq)
        11 il.number.increment: 3 → 4
        11 il.compare.ge-to-gt: >= → > (IL clt; ldc.i4.0; ceq → cgt)
        11 il.compare.ge-to-lt: >= → < (IL clt; ldc.i4.0; ceq → clt)
        11 il.number.increment: 4 → 5
        11 il.compare.eq-to-ne: == → != (IL ceq → ceq; ldc.i4.0; ceq)
        11 il.number.increment: 5 → 6
        11 il.compare.ne-to-eq: != → == (IL ceq; ldc.i4.0; ceq → ceq)
        12 il.number.increment: 4 → 5
        12 il.number.increment: 0 → 1
        12 il.compare.lt-to-le: < → <= (IL clt.un → cgt.un; ldc.i4.0; ceq)
        12 il.compare.lt-to-ge: < → >= (IL clt.un → clt.un; ldc.i4.0; ceq)
        12 il.number.increment: 1 → 2
        12 il.compare.le-to-lt: <= → < (IL cgt.un; ldc.i4.0; ceq → clt.un)
        12 il.compare.le-to-gt: <= → > (IL cgt.un; ldc.i4.0; ceq → cgt.un)
        12 il.number.increment: 2 → 3
        12 il.compare.gt-to-ge: > → >= (IL cgt.un → clt.un; ldc.i4.0; ceq)
        12 il.compare.gt-to-le: > → <= (IL cgt.un → cgt.un; ldc.i4.0; ceq)
        12 il.number.increment: 3 → 4
        12 il.compare.ge-to-gt: >= → > (IL clt.un; ldc.i4.0; ceq → cgt.un)
        12 il.compare.ge-to-lt: >= → < (IL clt.un; ldc.i4.0; ceq → clt.un)
        13 il.number.increment: 6 → 7
        13 il.number.increment: 0 → 1
        13 il.compare.lt-to-le: < → <= (IL clt → cgt; ldc.i4.0; ceq)
        13 il.compare.lt-to-ge: < → >= (IL clt → clt; ldc.i4.0; ceq)
        13 il.number.increment: 1 → 2
        13 il.compare.le-to-lt: <= → < (IL cgt.un; ldc.i4.0; ceq → clt.un)
        13 il.compare.le-to-gt: <= → > (IL cgt.un; ldc.i4.0; ceq → cgt.un)
        13 il.number.increment: 2 → 3
        13 il.compare.gt-to-ge: > → >= (IL cgt → clt; ldc.i4.0; ceq)
        13 il.compare.gt-to-le: > → <= (IL cgt → cgt; ldc.i4.0; ceq)
        13 il.number.increment: 3 → 4
        13 il.compare.ge-to-gt: >= → > (IL clt.un; ldc.i4.0; ceq → cgt.un)
        13 il.compare.ge-to-lt: >= → < (IL clt.un; ldc.i4.0; ceq → clt.un)
        13 il.number.increment: 4 → 5
        13 il.compare.eq-to-ne: == → != (IL ceq → ceq; ldc.i4.0; ceq)
        13 il.number.increment: 5 → 6
        13 il.compare.ne-to-eq: != → == (IL ceq; ldc.i4.0; ceq → ceq)
        14 il.number.increment: 4 → 5
        14 il.number.increment: 0 → 1
        14 il.compare.eq-to-ne: == → != (IL ceq → ceq; ldc.i4.0; ceq)
        14 il.number.increment: 1 → 2
        14 il.compare.ne-to-eq: != null → == null (IL cgt.un → ceq)
        14 il.number.increment: 2 → 3
        14 il.compare.eq-to-ne: == → != (IL ceq → ceq; ldc.i4.0; ceq)
        14 il.number.increment: 3 → 4
        14 il.compare.eq-to-ne: == → != (IL ceq → ceq; ldc.i4.0; ceq)
        15 il.compare.eq-to-ne: == → != (IL ceq → ceq; ldc.i4.0; ceq)
        16 il.compare.eq-to-ne: == → != (IL ceq → ceq; ldc.i4.0; ceq)
        19 il.branch.ge-to-gt: branch if >= → branch if > (IL bge → bgt)
        19 il.branch.ge-to-lt: branch if >= → branch if < (IL bge → blt)
        19 il.number.increment: 1 → 2
        20 il.branch.gt-to-ge: branch if > → branch if >= (IL bgt → bge)
        20 il.branch.gt-to-le: branch if > → branch if <= (IL bgt → ble)
        20 il.number.increment: 2 → 3
        21 il.branch.le-to-lt: branch if <= → branch if < (IL ble → blt)
        21 il.branch.le-to-gt: branch if <= → branch if > (IL ble → bgt)
        21 il.number.increment: 3 → 4
        22 il.branch.lt-to-le: branch if < → branch if <= (IL blt → ble)
        22 il.branch.lt-to-ge: branch if < → branch if >= (IL blt → bge)
        22 il.number.increment: 4 → 5
        23 il.branch.ne-to-eq: branch if != → branch if == (IL bne.un → beq)
        23 il.number.increment: 5 → 6
        24 il.branch.eq-to-ne: branch if == → branch if != (IL beq → bne.un)
        24 il.number.increment: 6 → 7
        25 il.number.increment: 7 → 8
        29 il.branch.ge-to-gt: branch if >= → branch if > (IL bge.un → bgt.un)
        29 il.branch.ge-to-lt: branch if >= → branch if < (IL bge.un → blt.un)
        29 il.number.increment: 1 → 2
        30 il.branch.gt-to-ge: branch if > → branch if >= (IL bgt.un → bge.un)
        30 il.branch.gt-to-le: branch if > → branch if <= (IL bgt.un → ble.un)
        30 il.number.increment: 2 → 3
        31 il.branch.le-to-lt: branch if <= → branch if < (IL ble.un → blt.un)
        31 il.branch.le-to-gt: branch if <= → branch if > (IL ble.un → bgt.un)
        31 il.number.increment: 3 → 4
        32 il.branch.lt-to-le: branch if < → branch if <= (IL blt.un → ble.un)
        32 il.branch.lt-to-ge: branch if < → branch if >= (IL blt.un → bge.un)
        32 il.number.increment: 4 → 5
        33 il.number.increment: 5 → 6
        37 il.branch.false-to-true: the branch's condition negated (IL brfalse → brtrue)
        37 il.number.increment: 1 → 2
        38 il.branch.true-to-false: the branch's condition negated (IL brtrue → brfalse)
        38 il.number.increment: 2 → 3
        39 il.branch.true-to-false: the branch's condition negated (IL brtrue → brfalse)
        40 il.branch.true-to-false: the branch's condition negated (IL brtrue → brfalse)
        40 il.number.increment: 4 → 5
        40 il.number.increment: 3 → 4
        42 il.arith.div-to-mul: / → * (IL div → mul)
        42 il.arith.rem-to-mul: % → * (IL rem → mul)
        42 il.arith.add-to-sub: + → - (IL add → sub)
        42 il.bitwise.shr-to-shl: >> → << (IL shr → shl)
        42 il.arith.add-to-sub: + → - (IL add → sub)
        """);

    [Fact]
    public void Constants_and_code_that_handles_pointers() => MutantList.CheckIl(
        """
        using System;
        public class C
        {
            private bool _field; private static bool s_field; private int _number;
            private static readonly int s_once = 5;
            static C() { s_field = true; }
            public C(bool a) { _field = false; }
            public static bool True() => true;
            public static object Boxed() => true;
            public void Store(bool p) { _field = true; s_field = false; p = true; _number = 1; bool local = true; Take(local); Take(false); Take(1); Two(0, true); Two(true, 1); new C(true); Array(true); }
            private void Take(bool a) { }
            private void Take(int a) { }
            private void Two(int a, bool b) { }
            private void Two(bool a, int b) { }
            private static void Array(params bool[] a) { }
            public int Zero() => 0;
            public int Large() => int.MaxValue;
            public long Long() => long.MaxValue;
            public float Float() => 1.5f;
            public float FloatTooLarge() => 1e30f;
            public float Infinite() => float.PositiveInfinity;
            public double Double() => -2.5;
            public double DoubleTooLarge() => 1e300;
            public double NotANumber() => double.NaN;
            public string Text() => "abc";
            public string Empty() => "";
            public string Escapes() => "a\\b\"c\nd\re";
            public string Long40() => "1234567890123456789012345678901234567890";
            public string Long41() => "1234567890123456789012345678901234567890X";
            public decimal Decimal() => 1.5m;
            public unsafe int Pointer(int* p, int a) => a + 1;
            public unsafe int PointerLocal(int a) { int* p = &a; return a - 1; }
            public unsafe int Pinned(int[] a) { fixed (int* p = a) { return a.Length * 2; } }
            public int Stackalloc(int a) { Span<int> s = stackalloc int[4]; return a + 2; }
            public int Unsafely(int a) => System.Runtime.CompilerServices.Unsafe.As<int, int>(ref a) + 1;
            public int Marshalled(int a) => System.Runtime.InteropServices.Marshal.SizeOf<int>() + a;
            public int Memory(int[] a) => System.Runtime.InteropServices.MemoryMarshal.GetReference<int>(a) + 1;
            public unsafe int FunctionPointer(delegate*<int, int> f, int a) => a + 3;
            public int Refs(ref int a) { a += 4; return a; }
        }
        """,
        OptimizationLevel.Release,
        """
        5 il.number.increment: 5 → 6
        6 il.boolean.true-to-false: true → false
        7 il.boolean.false-to-true: false → true
        8 il.boolean.true-to-false: true → false
        9 il.number.increment: 1 → 2
        10 il.boolean.true-to-false: true → false
        10 il.boolean.false-to-true: false → true
        10 il.boolean.true-to-false: true → false
        10 il.number.increment: 1 → 2
        10 il.boolean.true-to-false: true → false
        10 il.boolean.false-to-true: false → true
        10 il.number.increment: 1 → 2
        10 il.number.increment: 0 → 1
        10 il.boolean.true-to-false: true → false
        10 il.number.increment: 1 → 2
        10 il.number.increment: 1 → 2
        10 il.boolean.true-to-false: true → false
        10 il.number.increment: 1 → 2
        10 il.number.increment: 0 → 1
        10 il.number.increment: 1 → 2
        16 il.number.increment: 0 → 1
        17 il.number.increment: 2147483647 → -2147483648
        18 il.number.increment: 9223372036854775807 → -9223372036854775808
        19 il.number.increment: 1.5 → 2.5
        22 il.number.increment: -2.5 → -1.5
        25 il.string.to-empty: "abc" → ""
        26 il.string.empty-to-text: "" → "mutate.net"
        27 il.string.to-empty: "a\\b\"c\nd\re" → ""
        28 il.string.to-empty: "1234567890123456789012345678901234567890" → ""
        29 il.string.to-empty: "1234567890123456789012345678901234567890…" → ""
        30 il.number.increment: 15 → 16
        30 il.number.increment: 0 → 1
        30 il.number.increment: 0 → 1
        30 il.number.increment: 0 → 1
        30 il.number.increment: 1 → 2
        32 il.number.increment: 1 → 2
        32 il.arith.sub-to-add: - → + (IL sub → add)
        33 il.branch.false-to-true: the branch's condition negated (IL brfalse → brtrue)
        33 il.branch.true-to-false: the branch's condition negated (IL brtrue → brfalse)
        39 il.number.increment: 4 → 5
        39 il.arith.add-to-sub: + → - (IL add → sub)
        """);

    [Fact]
    public void Handlers_state_machines_and_generics_of_debug_code() => MutantList.CheckIl(
        """
        using System;
        using System.Collections.Generic;
        using System.Runtime.CompilerServices;
        using System.Threading.Tasks;
        public static class C
        {
            public static int Handlers(int a)
            {
                int r = 0;
                try
                {
                    r = 10 / a;
                }
                catch (DivideByZeroException e) when (e.Message != null)
                {
                    r = 11;
                }
                catch (Exception)
                {
                    r = 12;
                }
                finally
                {
                    r += 13;
                }
                return r;
            }
            public static string Table(int a)
            {
                switch (a)
                {
                    case 0: return "zero";
                    case 1: return "one";
                    case 2: return "two";
                    case 3: return "three";
                    default: return "many";
                }
            }
            public static bool Both(bool a, bool b, int c) => a && b || c > 1;
            public static bool AsArgument(int a, int b) => a <= b == b <= a;
            public static IEnumerable<int> Iterator(int a)
            {
                for (int i = 0; i < a; i++)
                {
                    yield return i * 2;
                }
            }
            public static async Task<int> Async(int a)
            {
                await Task.Delay(20);
                return a + 21;
            }
            public static Func<int, int> Closure(int a) => b => a * b;
            [ModuleInitializer]
            internal static void Initialize() { s_n = 30; }
            private static int s_n = 31;
            public static T Constrained<T>(T a) where T : IComparable<T> => a.CompareTo(a) > 32 ? a : default;
            public static long Tail(int a) { for (int i = 0; i < 3; i++) { a += i; } return a; }
        }
        """,
        OptimizationLevel.Debug,
        """
        9 il.number.increment: 0 → 1
        12 il.number.increment: 10 → 11
        12 il.arith.div-to-mul: / → * (IL div → mul)
        14 il.compare.ne-to-eq: != null → == null (IL cgt.un → ceq)
        16 il.number.increment: 11 → 12
        20 il.number.increment: 12 → 13
        24 il.number.increment: 13 → 14
        24 il.arith.add-to-sub: + → - (IL add → sub)
        32 il.string.to-empty: "zero" → ""
        33 il.string.to-empty: "one" → ""
        34 il.string.to-empty: "two" → ""
        35 il.string.to-empty: "three" → ""
        36 il.string.to-empty: "many" → ""
        39 il.bitwise.and-to-or: & → | (IL and → or)
        39 il.branch.true-to-false: the branch's condition negated (IL brtrue → brfalse)
        39 il.number.increment: 1 → 2
        39 il.compare.gt-to-ge: > → >= (IL cgt → clt; ldc.i4.0; ceq)
        39 il.compare.gt-to-le: > → <= (IL cgt → cgt; ldc.i4.0; ceq)
        39 il.boolean.true-to-false: true → false
        40 il.compare.le-to-lt: <= → < (IL cgt; ldc.i4.0; ceq → clt)
        40 il.compare.le-to-gt: <= → > (IL cgt; ldc.i4.0; ceq → cgt)
        40 il.compare.le-to-lt: <= → < (IL cgt; ldc.i4.0; ceq → clt)
        40 il.compare.le-to-gt: <= → > (IL cgt; ldc.i4.0; ceq → cgt)
        40 il.compare.eq-to-ne: == → != (IL ceq → ceq; ldc.i4.0; ceq)
        45 il.number.increment: 2 → 3
        45 il.arith.mul-to-div: * → / (IL mul → div)
        45 il.boolean.true-to-false: true → false
        43 il.number.increment: 1 → 2
        43 il.arith.add-to-sub: + → - (IL add → sub)
        43 il.compare.lt-to-le: < → <= (IL clt → cgt; ldc.i4.0; ceq)
        43 il.compare.lt-to-ge: < → >= (IL clt → clt; ldc.i4.0; ceq)
        43 il.branch.true-to-false: the branch's condition negated (IL brtrue → brfalse)
        47 il.boolean.false-to-true: false → true
        50 il.number.increment: 20 → 21
        51 il.number.increment: 21 → 22
        51 il.arith.add-to-sub: + → - (IL add → sub)
        53 il.arith.mul-to-div: * → / (IL mul → div)
        55 il.number.increment: 30 → 31
        56 il.number.increment: 31 → 32
        57 il.number.increment: 32 → 33
        57 il.branch.gt-to-ge: branch if > → branch if >= (IL bgt → bge)
        57 il.branch.gt-to-le: branch if > → branch if <= (IL bgt → ble)
        58 il.number.increment: 0 → 1
        58 il.arith.add-to-sub: + → - (IL add → sub)
        58 il.number.increment: 1 → 2
        58 il.arith.add-to-sub: + → - (IL add → sub)
        58 il.number.increment: 3 → 4
        58 il.compare.lt-to-le: < → <= (IL clt → cgt; ldc.i4.0; ceq)
        58 il.compare.lt-to-ge: < → >= (IL clt → clt; ldc.i4.0; ceq)
        58 il.branch.true-to-false: the branch's condition negated (IL brtrue → brfalse)
        """);
}

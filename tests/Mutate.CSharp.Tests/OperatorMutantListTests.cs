namespace MutateNet.CSharp.Tests;

/// <summary>What each operator, literal and string mutator makes of every form it handles, and of the forms it leaves alone.</summary>
public sealed class OperatorMutantListTests
{
    [Fact]
    public void Binary_operators() => MutantList.Check(
        """
        public static class C
        {
            public static int Arithmetic(int a, int b, bool f, bool g)
            {
                int r = a + b;
                r = a - b;
                r = a * b;
                r = a / b;
                r = a % b;
                r = a & b;
                r = a | b;
                r = a ^ b;
                r = a << b;
                r = a >> b;
                r = a >>> b;
                return r;
            }

            public static bool Compare(int a, int b, bool f, bool g)
            {
                bool r = a < b;
                r = a <= b;
                r = a > b;
                r = a >= b;
                r = a == b;
                r = a != b;
                r = f && g;
                r = f || g;
                r = f ^ g;
                return r;
            }
        }
        """,
        ["arith.", "bit.", "rel.", "eq.", "logic."],
        [],
        """
        arith.plus-to-minus: a + b => a - b
        arith.minus-to-plus: a - b => a + b
        arith.mul-to-div: a * b => a / b
        arith.div-to-mul: a / b => a * b
        arith.mod-to-mul: a % b => a * b
        bit.and-to-or: a & b => a | b
        bit.or-to-and: a | b => a & b
        bit.xor-to-and: a ^ b => a & b
        bit.xor-to-not: a ^ b => ~(a ^ b)
        bit.shl-to-shr: a << b => a >> b
        bit.shl-to-ushr: a << b => a >>> b
        bit.shr-to-shl: a >> b => a << b
        bit.shr-to-ushr: a >> b => a >>> b
        bit.ushr-to-shl: a >>> b => a << b
        bit.ushr-to-shr: a >>> b => a >> b
        rel.lt-to-le: a < b => a <= b
        rel.lt-to-ge: a < b => a >= b
        rel.le-to-lt: a <= b => a < b
        rel.le-to-gt: a <= b => a > b
        rel.gt-to-ge: a > b => a >= b
        rel.gt-to-le: a > b => a <= b
        rel.ge-to-gt: a >= b => a > b
        rel.ge-to-lt: a >= b => a < b
        eq.eq-to-ne: a == b => a != b
        eq.ne-to-eq: a != b => a == b
        logic.and-to-or: f && g => f || g
        logic.or-to-and: f || g => f && g
        bit.xor-to-and: f ^ g => f & g
        logic.xor-to-eq: f ^ g => f == g
        """);

    [Fact]
    public void Compound_assignments() => MutantList.Check(
        """
        #nullable enable
        using System;
        public sealed class C
        {
            public event EventHandler? Changed;
            public int N;

            public string M(int a, int b, string? s, EventHandler h, dynamic d)
            {
                a += b;
                a -= b;
                a *= b;
                a /= b;
                a %= b;
                a &= b;
                a |= b;
                a ^= b;
                a <<= b;
                a >>= b;
                a >>>= b;
                s ??= "x";
                s += "y";
                Changed += h;
                Changed -= h;
                int c = a += b;
                N = (N += 1);
                return s + a + c;
            }
        }
        """,
        ["assign.", "null."],
        [],
        """
        assign.add-to-sub: a += b => a -= b
        assign.sub-to-add: a -= b => a += b
        assign.mul-to-div: a *= b => a /= b
        assign.div-to-mul: a /= b => a *= b
        assign.mod-to-mul: a %= b => a *= b
        assign.and-to-or: a &= b => a |= b
        assign.and-to-xor: a &= b => a ^= b
        assign.or-to-and: a |= b => a &= b
        assign.or-to-xor: a |= b => a ^= b
        assign.xor-to-and: a ^= b => a &= b
        assign.xor-to-or: a ^= b => a |= b
        assign.shl-to-shr: a <<= b => a >>= b
        assign.shl-to-ushr: a <<= b => a >>>= b
        assign.shr-to-shl: a >>= b => a <<= b
        assign.shr-to-ushr: a >>= b => a >>>= b
        assign.ushr-to-shl: a >>>= b => a <<= b
        assign.ushr-to-shr: a >>>= b => a >>= b
        assign.coalesce-to-plain: s ??= "x" => s = "x"
        assign.add-to-sub: a += b => a -= b
        assign.add-to-sub: N += 1 => N -= 1
        """);

    [Fact]
    public void Unary_operators_and_checked() => MutantList.Check(
        """
        public static class C
        {
            public static int M(int a, bool f, uint u)
            {
                int r = ++a;
                r = --a;
                r = a++;
                r = a--;
                ++a;
                --a;
                a++;
                a--;
                r = -a;
                r = +a;
                r = ~a;
                bool g = !f;
                long l = -u;
                r = checked(a + 1);
                return checked((int)u);
            }

            public static string N(string? s) => s!;
        }
        """,
        ["unary.", "logic.", "checked."],
        [],
        """
        unary.preinc-to-predec: ++a => --a
        unary.predec-to-preinc: --a => ++a
        unary.postinc-to-postdec: a++ => a--
        unary.postdec-to-postinc: a-- => a++
        unary.preinc-to-predec: ++a => --a
        unary.predec-to-preinc: --a => ++a
        unary.postinc-to-postdec: a++ => a--
        unary.postdec-to-postinc: a-- => a++
        unary.remove-negate: -a => a
        unary.plus-to-minus: +a => -a
        unary.remove-bitwise-not: ~a => a
        logic.remove-not: !f => f
        checked.remove: checked(a + 1) => (a + 1)
        checked.remove: checked((int)u) => ((int)u)
        """);

    [Fact]
    public void Literals_and_the_flag_of_ConfigureAwait() => MutantList.Check(
        """"
        using System;
        using System.Text;
        using System.Threading.Tasks;
        public static class C
        {
            public static object M(int n, StringBuilder b, bool f)
            {
                bool t = true;
                t = false;
                while (true) { if (n++ > 3) break; }
                do { n++; } while (false);
                for (; true;) { break; }
                string s = "text";
                s = "";
                s = @"a\b";
                s = """raw""";
                s = """
                    lines
                    of text
                    """;
                s = $"n = {n}";
                s = $"";
                s = $"only text";
                s = string.Empty;
                Type[] none = Type.EmptyTypes;
                Guid empty = Guid.Empty;
                FormattableString format = $"{n} items";
                b.Append($"to a handler {n}");
                ReadOnlySpan<byte> bytes = "utf8"u8;
                char c = 'x';
                return s + empty + format + none + bytes.Length + c + t;
            }

            public static async Task Await(Task task, Other other)
            {
                await task.ConfigureAwait(false);
                await task.ConfigureAwait(true);
                await task.ConfigureAwait(ConfigureAwaitOptions.None);
                await task.ConfigureAwait(continueOnCapturedContext: false);
                other.ConfigureAwait(false);
                Flag(true);
                await Task.Yield();
            }

            private static void Flag(bool f) { }
        }
        public sealed class Other { public void ConfigureAwait(bool f) { } }
        """",
        ["bool.", "string.", "async."],
        [],
        """"
        bool.true-to-false: true => false
        bool.false-to-true: false => true
        string.to-empty: "text" => ""
        string.empty-to-filled: "" => "mutate.net"
        string.to-empty: @"a\b" => ""
        string.to-empty: """raw""" => ""
        string.to-empty: """ lines of text """ => ""
        string.interpolated-to-empty: $"n = {n}" => ""
        string.interpolated-to-empty: $"only text" => ""
        string.empty-field-to-filled: string.Empty => "mutate.net"
        string.interpolated-to-empty: $"{n} items" => (global::System.FormattableString)$""
        async.configure-await-capture: task.ConfigureAwait(false) => global::MutateNet.Runtime.MutantAwait.ResumeOnCapturedContext(task)
        async.configure-await-release: task.ConfigureAwait(true) => global::MutateNet.Runtime.MutantAwait.ResumeOffCapturedContext(task)
        bool.false-to-true: false => true
        bool.true-to-false: true => false
        """");

    [Fact]
    public void ConfigureAwait_on_every_task_type() => MutantList.Check(
        """
        using System.Threading.Tasks;
        public static class C
        {
            public static async Task<int> Await(Task task, Task<int> number, ValueTask value, ValueTask<int> last)
            {
                await task.ConfigureAwait(false);
                int n = await number.ConfigureAwait(false);
                await value.ConfigureAwait(false);
                n += await last.ConfigureAwait(false);
                await task.ConfigureAwait(true);
                n += await number.ConfigureAwait(true);
                await value.ConfigureAwait(true);
                return n + await last.ConfigureAwait(true);
            }
        }
        """,
        ["async."],
        [],
        """
        async.configure-await-capture: task.ConfigureAwait(false) => global::MutateNet.Runtime.MutantAwait.ResumeOnCapturedContext(task)
        async.configure-await-capture: number.ConfigureAwait(false) => global::MutateNet.Runtime.MutantAwait.ResumeOnCapturedContext(number)
        async.configure-await-capture: value.ConfigureAwait(false) => global::MutateNet.Runtime.MutantAwait.ResumeOnCapturedContext(value)
        async.configure-await-capture: last.ConfigureAwait(false) => global::MutateNet.Runtime.MutantAwait.ResumeOnCapturedContext(last)
        async.configure-await-release: task.ConfigureAwait(true) => global::MutateNet.Runtime.MutantAwait.ResumeOffCapturedContext(task)
        async.configure-await-release: number.ConfigureAwait(true) => global::MutateNet.Runtime.MutantAwait.ResumeOffCapturedContext(number)
        async.configure-await-release: value.ConfigureAwait(true) => global::MutateNet.Runtime.MutantAwait.ResumeOffCapturedContext(value)
        async.configure-await-release: last.ConfigureAwait(true) => global::MutateNet.Runtime.MutantAwait.ResumeOffCapturedContext(last)
        """);

    [Fact]
    public void Null_coalescing() => MutantList.Check(
        """
        public static class C
        {
            public static object?[] M(string? a, string b, string? c, int? n, int m, int? k, object? o, dynamic? d) =>
                [a ?? b, a ?? c, n ?? m, n ?? k, a ?? null, o ?? b, o ?? m, a ?? throw new System.Exception()];

            public static T G<T>(T? x, T y) where T : class => x ?? y;
        }
        """,
        ["null."],
        [],
        """
        null.coalesce-left: a ?? b => a
        null.coalesce-right: a ?? b => b
        null.coalesce-swap: a ?? b => b ?? a
        null.coalesce-left: a ?? c => a
        null.coalesce-right: a ?? c => c
        null.coalesce-swap: a ?? c => c ?? a
        null.coalesce-right: n ?? m => m
        null.coalesce-left: n ?? k => n
        null.coalesce-right: n ?? k => k
        null.coalesce-swap: n ?? k => k ?? n
        null.coalesce-left: o ?? b => o
        null.coalesce-swap: o ?? b => b ?? o
        null.coalesce-left: o ?? m => o
        null.coalesce-left: a ?? throw new System.Exception() => a
        null.coalesce-left: x ?? y => x
        null.coalesce-right: x ?? y => y
        null.coalesce-swap: x ?? y => y ?? x
        """);

    [Fact]
    public void Interpolated_strings_of_other_types() => MutantList.Check(
        """
        using System;
        public static class C
        {
            public static object[] M(int n)
            {
                FormattableString a = $"a{n}";
                IFormattable? b = $"b{n}";
                object c = $"c{n}";
                return [a, b, c, F($"d{n}"), G($"e{n}")];
            }

            private static string F(FormattableString s) => FormattableString.Invariant(s);
            private static T G<T>(T value) => value;
        }
        """,
        ["string."],
        [],
        """
        string.interpolated-to-empty: $"a{n}" => (global::System.FormattableString)$""
        string.interpolated-to-empty: $"b{n}" => (global::System.IFormattable)$""
        string.interpolated-to-empty: $"c{n}" => ""
        string.interpolated-to-empty: $"d{n}" => (global::System.FormattableString)$""
        string.interpolated-to-empty: $"e{n}" => ""
        """);

    [Fact]
    public void Linq_operators() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        public static class Mine { public static int First(this string s) => 1; public static int Last(this string s) => 2; }
        public static class C
        {
            public static object[] M(List<int> xs, IOrderedEnumerable<int> sorted, IQueryable<int> query, string s, int[] a) =>
            [
                xs.First(), xs.Last(), xs.FirstOrDefault(), xs.LastOrDefault(), xs.Any(x => x > 0), xs.All(x => x > 0), xs.Any(),
                xs.OrderBy(x => x), xs.OrderByDescending(x => x), sorted.ThenBy(x => x), sorted.ThenByDescending(x => x), a.Order(), a.OrderDescending(),
                xs.Skip(1), xs.Take(1), xs.SkipWhile(x => x > 0), xs.TakeWhile(x => x > 0), xs.SkipLast(1), xs.TakeLast(1),
                xs.Min(), xs.Max(), xs.MinBy(x => x), xs.MaxBy(x => x), xs.Union(a), xs.Intersect(a), xs.UnionBy(a, x => x), xs.IntersectBy(a, x => x),
                xs.Concat(a), xs.Except(a), Enumerable.Prepend(xs, 1), Enumerable.Append(xs, 1), xs.ElementAt(1), xs.ElementAtOrDefault(1),
                xs.Single(), xs.SingleOrDefault(), xs.Sum(), xs.Average(), xs.Count(), xs.Distinct(), Enumerable.Reverse(a),
                query.First(), Enumerable.First<int>(xs), xs.Distinct<int>(), s.First(), "s".Last(), xs.Contains(1),
            ];

            public static int Static(int[] xs) => First(xs);
            private static int First(int[] xs) => xs.Length;
        }
        """,
        ["linq."],
        [],
        """
        linq.first-to-last: xs.First() => xs.Last()
        linq.first-to-firstordefault: xs.First() => xs.FirstOrDefault()
        linq.last-to-first: xs.Last() => xs.First()
        linq.last-to-lastordefault: xs.Last() => xs.LastOrDefault()
        linq.firstordefault-to-lastordefault: xs.FirstOrDefault() => xs.LastOrDefault()
        linq.firstordefault-to-first: xs.FirstOrDefault() => xs.First()
        linq.lastordefault-to-firstordefault: xs.LastOrDefault() => xs.FirstOrDefault()
        linq.lastordefault-to-last: xs.LastOrDefault() => xs.Last()
        linq.any-to-all: xs.Any(x => x > 0) => xs.All(x => x > 0)
        linq.all-to-any: xs.All(x => x > 0) => xs.Any(x => x > 0)
        linq.orderby-to-orderbydescending: xs.OrderBy(x => x) => xs.OrderByDescending(x => x)
        linq.orderbydescending-to-orderby: xs.OrderByDescending(x => x) => xs.OrderBy(x => x)
        linq.thenby-to-thenbydescending: sorted.ThenBy(x => x) => sorted.ThenByDescending(x => x)
        linq.thenbydescending-to-thenby: sorted.ThenByDescending(x => x) => sorted.ThenBy(x => x)
        linq.order-to-orderdescending: a.Order() => a.OrderDescending()
        linq.orderdescending-to-order: a.OrderDescending() => a.Order()
        linq.skip-to-take: xs.Skip(1) => xs.Take(1)
        linq.take-to-skip: xs.Take(1) => xs.Skip(1)
        linq.skipwhile-to-takewhile: xs.SkipWhile(x => x > 0) => xs.TakeWhile(x => x > 0)
        linq.takewhile-to-skipwhile: xs.TakeWhile(x => x > 0) => xs.SkipWhile(x => x > 0)
        linq.skiplast-to-takelast: xs.SkipLast(1) => xs.TakeLast(1)
        linq.takelast-to-skiplast: xs.TakeLast(1) => xs.SkipLast(1)
        linq.min-to-max: xs.Min() => xs.Max()
        linq.max-to-min: xs.Max() => xs.Min()
        linq.minby-to-maxby: xs.MinBy(x => x) => xs.MaxBy(x => x)
        linq.maxby-to-minby: xs.MaxBy(x => x) => xs.MinBy(x => x)
        linq.union-to-intersect: xs.Union(a) => xs.Intersect(a)
        linq.intersect-to-union: xs.Intersect(a) => xs.Union(a)
        linq.unionby-to-intersectby: xs.UnionBy(a, x => x) => xs.IntersectBy(a, x => x)
        linq.intersectby-to-unionby: xs.IntersectBy(a, x => x) => xs.UnionBy(a, x => x)
        linq.concat-to-except: xs.Concat(a) => xs.Except(a)
        linq.except-to-concat: xs.Except(a) => xs.Concat(a)
        linq.prepend-to-append: Enumerable.Prepend(xs, 1) => Enumerable.Append(xs, 1)
        linq.append-to-prepend: Enumerable.Append(xs, 1) => Enumerable.Prepend(xs, 1)
        linq.elementat-to-elementatordefault: xs.ElementAt(1) => xs.ElementAtOrDefault(1)
        linq.elementatordefault-to-elementat: xs.ElementAtOrDefault(1) => xs.ElementAt(1)
        linq.single-to-singleordefault: xs.Single() => xs.SingleOrDefault()
        linq.singleordefault-to-single: xs.SingleOrDefault() => xs.Single()
        linq.sum-to-max: xs.Sum() => xs.Max()
        linq.count-to-sum: xs.Count() => xs.Sum()
        linq.remove-distinct: xs.Distinct() => xs.AsEnumerable()
        linq.remove-reverse: Enumerable.Reverse(a) => Enumerable.AsEnumerable(a)
        linq.first-to-last: query.First() => query.Last()
        linq.first-to-firstordefault: query.First() => query.FirstOrDefault()
        linq.first-to-last: Enumerable.First<int>(xs) => Enumerable.Last<int>(xs)
        linq.first-to-firstordefault: Enumerable.First<int>(xs) => Enumerable.FirstOrDefault<int>(xs)
        linq.remove-distinct: xs.Distinct<int>() => xs.AsEnumerable()
        """);

    [Fact]
    public void String_and_math_methods() => MutantList.Check(
        """
        using System;
        public static class Mine { public static double Floor(double d) => d; public static double Ceiling(double d) => d; }
        public static class C
        {
            public static object[] Strings(string s, char[] cs) =>
            [
                s.StartsWith("a"), s.EndsWith("a"), s.TrimStart(), s.TrimEnd(), s.ToUpper(), s.ToLower(), s.ToUpperInvariant(), s.ToLowerInvariant(),
                s.PadLeft(1), s.PadRight(1), s.IndexOf('a'), s.LastIndexOf('a'), s.IndexOfAny(cs), s.LastIndexOfAny(cs), s.Contains('a'),
            ];

            public static object[] Doubles(double d) =>
            [
                Math.Floor(d), Math.Ceiling(d), Math.Min(d, 1), Math.Max(d, 1), Math.MinMagnitude(d, 1), Math.MaxMagnitude(d, 1),
                Math.Exp(d), Math.Log(d), Math.Log(d, 2), Math.Pow(d, 2), Math.Sin(d), Math.Cos(d), Math.Tan(d), Math.Sinh(d), Math.Cosh(d), Math.Tanh(d),
                Math.Asin(d), Math.Acos(d), Math.Atan(d), Math.Asinh(d), Math.Acosh(d), Math.Atanh(d), Math.BitIncrement(d), Math.BitDecrement(d),
                Math.ReciprocalEstimate(d), Math.ReciprocalSqrtEstimate(d), Math.Abs(d), Mine.Floor(d),
            ];

            public static object[] Floats(float d) =>
            [
                MathF.Floor(d), MathF.Ceiling(d), MathF.Min(d, 1), MathF.Max(d, 1), MathF.MinMagnitude(d, 1), MathF.MaxMagnitude(d, 1),
                MathF.Exp(d), MathF.Log(d), MathF.Log(d, 2), MathF.Pow(d, 2), MathF.Sin(d), MathF.Cos(d), MathF.Tan(d), MathF.Sinh(d), MathF.Cosh(d), MathF.Tanh(d),
                MathF.Asin(d), MathF.Acos(d), MathF.Atan(d), MathF.Asinh(d), MathF.Acosh(d), MathF.Atanh(d), MathF.BitIncrement(d), MathF.BitDecrement(d),
                MathF.ReciprocalEstimate(d), MathF.ReciprocalSqrtEstimate(d), MathF.Abs(d),
            ];
        }
        """,
        ["string.", "math."],
        [],
        """
        string.startswith-to-endswith: s.StartsWith("a") => s.EndsWith("a")
        string.to-empty: "a" => ""
        string.endswith-to-startswith: s.EndsWith("a") => s.StartsWith("a")
        string.to-empty: "a" => ""
        string.trimstart-to-trimend: s.TrimStart() => s.TrimEnd()
        string.trimend-to-trimstart: s.TrimEnd() => s.TrimStart()
        string.toupper-to-tolower: s.ToUpper() => s.ToLower()
        string.tolower-to-toupper: s.ToLower() => s.ToUpper()
        string.toupperinvariant-to-tolowerinvariant: s.ToUpperInvariant() => s.ToLowerInvariant()
        string.tolowerinvariant-to-toupperinvariant: s.ToLowerInvariant() => s.ToUpperInvariant()
        string.padleft-to-padright: s.PadLeft(1) => s.PadRight(1)
        string.padright-to-padleft: s.PadRight(1) => s.PadLeft(1)
        string.indexof-to-lastindexof: s.IndexOf('a') => s.LastIndexOf('a')
        string.lastindexof-to-indexof: s.LastIndexOf('a') => s.IndexOf('a')
        string.indexofany-to-lastindexofany: s.IndexOfAny(cs) => s.LastIndexOfAny(cs)
        string.lastindexofany-to-indexofany: s.LastIndexOfAny(cs) => s.IndexOfAny(cs)
        math.floor-to-ceiling: Math.Floor(d) => Math.Ceiling(d)
        math.ceiling-to-floor: Math.Ceiling(d) => Math.Floor(d)
        math.min-to-max: Math.Min(d, 1) => Math.Max(d, 1)
        math.max-to-min: Math.Max(d, 1) => Math.Min(d, 1)
        math.minmagnitude-to-maxmagnitude: Math.MinMagnitude(d, 1) => Math.MaxMagnitude(d, 1)
        math.maxmagnitude-to-minmagnitude: Math.MaxMagnitude(d, 1) => Math.MinMagnitude(d, 1)
        math.exp-to-log: Math.Exp(d) => Math.Log(d)
        math.log-to-exp: Math.Log(d) => Math.Exp(d)
        math.log-to-pow: Math.Log(d, 2) => Math.Pow(d, 2)
        math.pow-to-log: Math.Pow(d, 2) => Math.Log(d, 2)
        math.sin-to-sinh: Math.Sin(d) => Math.Sinh(d)
        math.sin-to-cos: Math.Sin(d) => Math.Cos(d)
        math.sin-to-tan: Math.Sin(d) => Math.Tan(d)
        math.cos-to-cosh: Math.Cos(d) => Math.Cosh(d)
        math.cos-to-sin: Math.Cos(d) => Math.Sin(d)
        math.cos-to-tan: Math.Cos(d) => Math.Tan(d)
        math.tan-to-tanh: Math.Tan(d) => Math.Tanh(d)
        math.tan-to-cos: Math.Tan(d) => Math.Cos(d)
        math.tan-to-sin: Math.Tan(d) => Math.Sin(d)
        math.sinh-to-sin: Math.Sinh(d) => Math.Sin(d)
        math.sinh-to-cosh: Math.Sinh(d) => Math.Cosh(d)
        math.sinh-to-tanh: Math.Sinh(d) => Math.Tanh(d)
        math.cosh-to-cos: Math.Cosh(d) => Math.Cos(d)
        math.cosh-to-sinh: Math.Cosh(d) => Math.Sinh(d)
        math.cosh-to-tanh: Math.Cosh(d) => Math.Tanh(d)
        math.tanh-to-tan: Math.Tanh(d) => Math.Tan(d)
        math.tanh-to-cosh: Math.Tanh(d) => Math.Cosh(d)
        math.tanh-to-sinh: Math.Tanh(d) => Math.Sinh(d)
        math.asin-to-asinh: Math.Asin(d) => Math.Asinh(d)
        math.asin-to-acos: Math.Asin(d) => Math.Acos(d)
        math.asin-to-atan: Math.Asin(d) => Math.Atan(d)
        math.acos-to-acosh: Math.Acos(d) => Math.Acosh(d)
        math.acos-to-asin: Math.Acos(d) => Math.Asin(d)
        math.acos-to-atan: Math.Acos(d) => Math.Atan(d)
        math.atan-to-atanh: Math.Atan(d) => Math.Atanh(d)
        math.atan-to-acos: Math.Atan(d) => Math.Acos(d)
        math.atan-to-asin: Math.Atan(d) => Math.Asin(d)
        math.asinh-to-asin: Math.Asinh(d) => Math.Asin(d)
        math.asinh-to-acosh: Math.Asinh(d) => Math.Acosh(d)
        math.asinh-to-atanh: Math.Asinh(d) => Math.Atanh(d)
        math.acosh-to-acos: Math.Acosh(d) => Math.Acos(d)
        math.acosh-to-asinh: Math.Acosh(d) => Math.Asinh(d)
        math.acosh-to-atanh: Math.Acosh(d) => Math.Atanh(d)
        math.atanh-to-atan: Math.Atanh(d) => Math.Atan(d)
        math.atanh-to-acosh: Math.Atanh(d) => Math.Acosh(d)
        math.atanh-to-asinh: Math.Atanh(d) => Math.Asinh(d)
        math.bitincrement-to-bitdecrement: Math.BitIncrement(d) => Math.BitDecrement(d)
        math.bitdecrement-to-bitincrement: Math.BitDecrement(d) => Math.BitIncrement(d)
        math.reciprocalestimate-to-reciprocalsqrtestimate: Math.ReciprocalEstimate(d) => Math.ReciprocalSqrtEstimate(d)
        math.reciprocalsqrtestimate-to-reciprocalestimate: Math.ReciprocalSqrtEstimate(d) => Math.ReciprocalEstimate(d)
        math.reciprocalsqrtestimate-to-sqrt: Math.ReciprocalSqrtEstimate(d) => Math.Sqrt(d)
        math.floor-to-ceiling: MathF.Floor(d) => MathF.Ceiling(d)
        math.ceiling-to-floor: MathF.Ceiling(d) => MathF.Floor(d)
        math.min-to-max: MathF.Min(d, 1) => MathF.Max(d, 1)
        math.max-to-min: MathF.Max(d, 1) => MathF.Min(d, 1)
        math.minmagnitude-to-maxmagnitude: MathF.MinMagnitude(d, 1) => MathF.MaxMagnitude(d, 1)
        math.maxmagnitude-to-minmagnitude: MathF.MaxMagnitude(d, 1) => MathF.MinMagnitude(d, 1)
        math.exp-to-log: MathF.Exp(d) => MathF.Log(d)
        math.log-to-exp: MathF.Log(d) => MathF.Exp(d)
        math.log-to-pow: MathF.Log(d, 2) => MathF.Pow(d, 2)
        math.pow-to-log: MathF.Pow(d, 2) => MathF.Log(d, 2)
        math.sin-to-sinh: MathF.Sin(d) => MathF.Sinh(d)
        math.sin-to-cos: MathF.Sin(d) => MathF.Cos(d)
        math.sin-to-tan: MathF.Sin(d) => MathF.Tan(d)
        math.cos-to-cosh: MathF.Cos(d) => MathF.Cosh(d)
        math.cos-to-sin: MathF.Cos(d) => MathF.Sin(d)
        math.cos-to-tan: MathF.Cos(d) => MathF.Tan(d)
        math.tan-to-tanh: MathF.Tan(d) => MathF.Tanh(d)
        math.tan-to-cos: MathF.Tan(d) => MathF.Cos(d)
        math.tan-to-sin: MathF.Tan(d) => MathF.Sin(d)
        math.sinh-to-sin: MathF.Sinh(d) => MathF.Sin(d)
        math.sinh-to-cosh: MathF.Sinh(d) => MathF.Cosh(d)
        math.sinh-to-tanh: MathF.Sinh(d) => MathF.Tanh(d)
        math.cosh-to-cos: MathF.Cosh(d) => MathF.Cos(d)
        math.cosh-to-sinh: MathF.Cosh(d) => MathF.Sinh(d)
        math.cosh-to-tanh: MathF.Cosh(d) => MathF.Tanh(d)
        math.tanh-to-tan: MathF.Tanh(d) => MathF.Tan(d)
        math.tanh-to-cosh: MathF.Tanh(d) => MathF.Cosh(d)
        math.tanh-to-sinh: MathF.Tanh(d) => MathF.Sinh(d)
        math.asin-to-asinh: MathF.Asin(d) => MathF.Asinh(d)
        math.asin-to-acos: MathF.Asin(d) => MathF.Acos(d)
        math.asin-to-atan: MathF.Asin(d) => MathF.Atan(d)
        math.acos-to-acosh: MathF.Acos(d) => MathF.Acosh(d)
        math.acos-to-asin: MathF.Acos(d) => MathF.Asin(d)
        math.acos-to-atan: MathF.Acos(d) => MathF.Atan(d)
        math.atan-to-atanh: MathF.Atan(d) => MathF.Atanh(d)
        math.atan-to-acos: MathF.Atan(d) => MathF.Acos(d)
        math.atan-to-asin: MathF.Atan(d) => MathF.Asin(d)
        math.asinh-to-asin: MathF.Asinh(d) => MathF.Asin(d)
        math.asinh-to-acosh: MathF.Asinh(d) => MathF.Acosh(d)
        math.asinh-to-atanh: MathF.Asinh(d) => MathF.Atanh(d)
        math.acosh-to-acos: MathF.Acosh(d) => MathF.Acos(d)
        math.acosh-to-asinh: MathF.Acosh(d) => MathF.Asinh(d)
        math.acosh-to-atanh: MathF.Acosh(d) => MathF.Atanh(d)
        math.atanh-to-atan: MathF.Atanh(d) => MathF.Atan(d)
        math.atanh-to-acosh: MathF.Atanh(d) => MathF.Acosh(d)
        math.atanh-to-asinh: MathF.Atanh(d) => MathF.Asinh(d)
        math.bitincrement-to-bitdecrement: MathF.BitIncrement(d) => MathF.BitDecrement(d)
        math.bitdecrement-to-bitincrement: MathF.BitDecrement(d) => MathF.BitIncrement(d)
        math.reciprocalestimate-to-reciprocalsqrtestimate: MathF.ReciprocalEstimate(d) => MathF.ReciprocalSqrtEstimate(d)
        math.reciprocalsqrtestimate-to-reciprocalestimate: MathF.ReciprocalSqrtEstimate(d) => MathF.ReciprocalEstimate(d)
        math.reciprocalsqrtestimate-to-sqrt: MathF.ReciprocalSqrtEstimate(d) => MathF.Sqrt(d)
        """);

    [Fact]
    public void Parts_of_string_calls() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        public static class Mine
        {
            public static string Trim(int a) => "x";
            public static string Substring(int a) => "x";
            public static bool IsNullOrEmpty(string s) => true;
        }
        public static class C
        {
            public static object[] M(string s, string? n, string[] xs, List<char> cs) =>
            [
                string.IsNullOrEmpty(s), string.IsNullOrEmpty(xs[0]), string.IsNullOrEmpty(value: n), String.IsNullOrWhiteSpace(s), string.IsNullOrWhiteSpace(n ?? s), string.IsNullOrEmpty("a".Trim()),
                s.Trim(), s.Trim('a'), s.Substring(1), s.Substring(1, 2), s.ElementAt(1), s.ElementAtOrDefault(1), cs.ElementAt(1), Enumerable.ElementAt(s, 1),
                Mine.Trim(1), Mine.Substring(1), Mine.IsNullOrEmpty(s), s.TrimEnd(), Trim(s), string.IsNullOrWhiteSpace(s.PadLeft(1)), string.IsNullOrEmpty(s.Length.ToString()),
            ];

            private static string Trim(string s) => s;
        }
        """,
        ["string.is", "string.trim-", "string.sub", "string.elem"],
        [],
        """
        string.isnullor-to-null-check: string.IsNullOrEmpty(s) => (s is null)
        string.isnullorempty-to-empty-check: string.IsNullOrEmpty(s) => (s == "")
        string.isnullor-to-null-check: string.IsNullOrEmpty(xs[0]) => ((xs[0])is null)
        string.isnullorempty-to-empty-check: string.IsNullOrEmpty(xs[0]) => ((xs[0]) == "")
        string.isnullor-to-null-check: string.IsNullOrEmpty(value: n) => (n is null)
        string.isnullorempty-to-empty-check: string.IsNullOrEmpty(value: n) => (n == "")
        string.isnullor-to-null-check: String.IsNullOrWhiteSpace(s) => (s is null)
        string.isnullorwhitespace-to-isnullorempty: String.IsNullOrWhiteSpace(s) => String.IsNullOrEmpty(s)
        string.isnullorwhitespace-to-blank-check: String.IsNullOrWhiteSpace(s) => (s?.Trim() == "")
        string.isnullor-to-null-check: string.IsNullOrWhiteSpace(n ?? s) => ((n ?? s)is null)
        string.isnullorwhitespace-to-isnullorempty: string.IsNullOrWhiteSpace(n ?? s) => string.IsNullOrEmpty(n ?? s)
        string.isnullorwhitespace-to-blank-check: string.IsNullOrWhiteSpace(n ?? s) => ((n ?? s)?.Trim() == "")
        string.isnullor-to-null-check: string.IsNullOrEmpty("a".Trim()) => (("a".Trim())is null)
        string.isnullorempty-to-empty-check: string.IsNullOrEmpty("a".Trim()) => (("a".Trim()) == "")
        string.trim-to-empty: "a".Trim() => ""
        string.trim-to-empty: s.Trim() => ""
        string.trim-to-empty: s.Trim('a') => ""
        string.substring-to-empty: s.Substring(1) => ""
        string.substring-to-empty: s.Substring(1, 2) => ""
        string.elementat-to-nul: s.ElementAt(1) => '\0'
        string.elementat-to-nul: s.ElementAtOrDefault(1) => '\0'
        string.isnullor-to-null-check: string.IsNullOrWhiteSpace(s.PadLeft(1)) => ((s.PadLeft(1))is null)
        string.isnullorwhitespace-to-isnullorempty: string.IsNullOrWhiteSpace(s.PadLeft(1)) => string.IsNullOrEmpty(s.PadLeft(1))
        string.isnullorwhitespace-to-blank-check: string.IsNullOrWhiteSpace(s.PadLeft(1)) => ((s.PadLeft(1))?.Trim() == "")
        string.isnullor-to-null-check: string.IsNullOrEmpty(s.Length.ToString()) => ((s.Length.ToString())is null)
        string.isnullorempty-to-empty-check: string.IsNullOrEmpty(s.Length.ToString()) => ((s.Length.ToString()) == "")
        """);

    [Fact]
    public void Regex_patterns() => MutantList.Check(
        """"
        using System;
        using System.Text.RegularExpressions;
        public static class Mine { public static bool IsMatch(string input, string pattern) => true; }
        public static class C
        {
            public static object[] M(string s, RegexOptions options) =>
            [
                new Regex("^a+$"), Regex.IsMatch(s, @"\d""+"), Regex.IsMatch(s, "a+", RegexOptions.IgnoreCase), new Regex("a+ # b*", RegexOptions.IgnorePatternWhitespace),
                new Regex("b+", options), Regex.IsMatch("c+", s), Mine.IsMatch(s, "d+"), Regex.Replace(s, pattern: "e+", replacement: "f+"), Regex.Split(s, ("g+")),
            ];

            public static Regex Field = new("h+");
        }
        """",
        ["regex."],
        [],
        """"
        regex.anchor-removal: "^a+$" => "a+$"
        regex.quantifier-removal: "^a+$" => "^a$"
        regex.quantifier-to-lazy: "^a+$" => "^a+?$"
        regex.quantifier-quantity: "^a+$" => "^a{0,}$"
        regex.quantifier-quantity: "^a+$" => "^a{2,}$"
        regex.anchor-removal: "^a+$" => "^a+"
        regex.shorthand-negation: @"\d""+" => @"\D""+"
        regex.shorthand-nullification: @"\d""+" => @"d""+"
        regex.shorthand-to-any: @"\d""+" => @"[\d\D]""+"
        regex.quantifier-removal: @"\d""+" => @"\d"""
        regex.quantifier-to-lazy: @"\d""+" => @"\d""+?"
        regex.quantifier-quantity: @"\d""+" => @"\d""{0,}"
        regex.quantifier-quantity: @"\d""+" => @"\d""{2,}"
        regex.quantifier-removal: "a+" => "a"
        regex.quantifier-to-lazy: "a+" => "a+?"
        regex.quantifier-quantity: "a+" => "a{0,}"
        regex.quantifier-quantity: "a+" => "a{2,}"
        regex.quantifier-removal: "e+" => "e"
        regex.quantifier-to-lazy: "e+" => "e+?"
        regex.quantifier-quantity: "e+" => "e{0,}"
        regex.quantifier-quantity: "e+" => "e{2,}"
        regex.quantifier-removal: "h+" => "h"
        regex.quantifier-to-lazy: "h+" => "h+?"
        regex.quantifier-quantity: "h+" => "h{0,}"
        regex.quantifier-quantity: "h+" => "h{2,}"
        """");
}

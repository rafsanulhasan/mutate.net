using Shouldly;

namespace MutateNet.CSharp.Tests;

/// <summary>The exact code of sources with every mutant placed: Is, Discard and Slow are the calls into the runtime switch.</summary>
public sealed class PlacedCodeTests
{
    [Fact]
    public void Bodies_statements_incrementors_and_nested_expressions() => MutantList.CheckPlaced(
        """
        using System;
        public static class C
        {
            public static int Nested(int a, int b) => a + b * 2;
            public static int Statement(int a)
            {
                a += 1; // kept
                return a;
            }
            public static int Loop(int n)
            {
                int s = 0;
                for (int i = 0; i < n; i++) s += i;
                return s;
            }
            public static int Get { get { return 1; } }
            public static void Bare(Action a) { a(); }
            public static bool If(bool a) { if (a) { return true; } return false; }
        }
        """,
        [],
        """
        using System;
        public static class C
        {
            public static int Nested(int a, int b) => (Is(1)?(a - b * 2):(a + (Is(2)?(b / 2):(b * 2))));
            public static int Statement(int a)
            {if(Is(3)){returndefault!;}else{
                if(Is(4)){}elseif(Is(5)){a -= 1;}else{a += 1;} // kept
                return a;
            }}
            public static int Loop(int n)
            {if(Is(6)){returndefault!;}else{
                int s = 0;
                for (int i = 0; (Is(7)?(true):Is(8)?(false):Is(9)?(!(i < n)):Is(10)?(i <= n):Is(11)?(i >= n):(i < n)); Discard((Is(12)?(i--):(i++)))) if(Is(13)){}elseif(Is(14)){s -= i;}else{s += i;}
                return s;
            }}
            public static int Get { get {if(Is(15)){returndefault!;}else{ return 1; }} }
            public static void Bare(Action a) {if(Is(16)){}else{ if(Is(17)){}else{a();} }}
            public static bool If(bool a) {if(Is(18)){returndefault!;}else{ if ((Is(19)?(true):Is(20)?(false):Is(21)?(!(a)):(a))) {if(Is(22)){}else{ return (Is(23)?(false):(true)); }} return (Is(24)?(true):(false)); }}
        }
        """);

    [Fact]
    public void Conditions_that_declare_out_variables_change_in_place() => MutantList.CheckPlaced(
        """
        public static class C
        {
            public static bool Out(string s) => int.TryParse(s, out int n) && n > 0;
            public static bool OrOut(string s) => !int.TryParse(s, out int n) || n < 0;
            public static bool Single(string s) { if (int.TryParse(s, out _)) return true; return false; }
            public static bool Both(string s, string t) => int.TryParse(s, out int n) && int.TryParse(t, out int m) && n == m;
            public static bool Conditional(string s, bool b) => (b && int.TryParse(s, out int n)) == true;
            public static bool Pattern(object o) => o is int n && n > 0;
            public static int Ternary(string s) => int.TryParse(s, out int n) ? n : 0;
            public static bool Late(string s, bool b) { return b && int.TryParse(s, out int n) && n > 1; }
            public static bool Discard(string s) => int.TryParse(s, out _) || s.Length > 3;
        }
        """,
        [],
        """
        public static class C
        {
            public static bool Out(string s) => ((int.TryParse(s, out int n))?(Is(1)||((Is(2)?(n >= 0):Is(3)?(n <= 0):(n > 0)))):(Is(1)&&(n > 0)));
            public static bool OrOut(string s) => ((((!int.TryParse(s, out int n))^Is(5)))?(!Is(4)||(n < 0)):(!Is(4)&&((Is(6)?(n <= 0):Is(7)?(n >= 0):(n < 0)))));
            public static bool Single(string s) {if(Is(8)){returndefault!;}else{ if ((Is(9)?(true):Is(10)?(false):Is(11)?(!(int.TryParse(s, out _))):(int.TryParse(s, out _)))) return (Is(12)?(false):(true)); return (Is(13)?(true):(false)); }}
            public static bool Both(string s, string t) => int.TryParse(s, out int n) && int.TryParse(t, out int m) && (Is(14)?(n != m):(n == m));
            public static bool Conditional(string s, bool b) => (((b && int.TryParse(s, out int n)) == (Is(16)?(false):(true)))^Is(15));
            public static bool Pattern(object o) => o is int n && (Is(17)?(n >= 0):Is(18)?(n <= 0):(n > 0));
            public static int Ternary(string s) => ((((int.TryParse(s, out int n))|Is(19))&!Is(20))^Is(21)) ? n : 0;
            public static bool Late(string s, bool b) {if(Is(22)){returndefault!;}else{ return b && int.TryParse(s, out int n) && (Is(23)?(n >= 1):Is(24)?(n <= 1):(n > 1)); }}
            public static bool Discard(string s) => (Is(25)?(int.TryParse(s, out _) && s.Length > 3):(int.TryParse(s, out _) || (Is(26)?(s.Length >= 3):Is(27)?(s.Length <= 3):(s.Length > 3))));
        }
        """);

    [Fact]
    public void Constants_expression_trees_and_void_bodies_stay_as_they_are() => MutantList.CheckPlaced(
        """
        using System;
        using System.Linq.Expressions;
        using System.Threading;
        using System.Threading.Tasks;
        public class C
        {
            private int _n;
            public const int K = 1 + 2;
            public enum E { A = 1 + 1 }
            [Obsolete("x" + "y")] public int Attributed(int a = 1 + 2) { const int L = 3 + 4; return a - L; }
            public Expression<Func<int, int>> Tree() => x => x + 1;
            public Func<int, int> Lambda() => x => x + 1;
            public string Name() => nameof(K) + "a";
            public string Format(int a) => $"{a + 1,5:x}";
            public int Case(int a) { switch (a) { case 1 + 1: return 2 - a; case int x when x > 3: goto case 1 + 1; default: return 0; } }
            public int? Chain(string s) => s?.Trim().Length + 1;
            public string Chained(string s) => s?.Trim().ToUpper();
            public void Void(int a) => _n = a + 1;
            public void Call(int a) => Change(a - 1);
            public Action<int> VoidLambda() => a => _n = a * 2;
            public Action Increment() => () => _n++;
            public async Task AsyncVoid(int a) => await Task.Delay(a + 1);
            public Func<Task> AsyncLambda(int a) => async () => await Task.Delay(a + 1);
            public int Property => _n + 1;
            public int this[int i] => i - _n;
            public int Set { get => _n; set => _n = value + 1; }
            private static int Change(int a) => a;
            public bool Is(object o) => o is > 3;
            public unsafe struct Buffer { public fixed int Data[2 * 4]; }
            public void Assign(int[] a, int i) { a[i + 1] = i - 1; (a[0], a[1]) = (a[1] + 1, a[0]); }
            public int By(ref int a) => Interlocked.Increment(ref a) + 1;
            public void Loop(int n) { for (n++; n < 3; Change(n), Interlocked.Increment(ref _n), GC.Collect()) { } }
        }
        """,
        [],
        """
        using System;
        using System.Linq.Expressions;
        using System.Threading;
        using System.Threading.Tasks;
        public class C
        {
            private int _n;
            public const int K = 1 + 2;
            public enum E { A = 1 + 1 }
            [Obsolete("x" + "y")] public int Attributed(int a = 1 + 2) {if(Is(1)){returndefault!;}else{ const int L = 3 + 4; return (Is(2)?(a + L):(a - L)); }}
            public Expression<Func<int, int>> Tree() => x => x + 1;
            public Func<int, int> Lambda() => x => (Is(3)?(x - 1):(x + 1));
            public string Name() => nameof(K) + (Is(4)?(""):("a"));
            public string Format(int a) => (Is(5)?(""):($"{(Is(6)?(a - 1):(a + 1)),5:x}"));
            public int Case(int a) {if(Is(7)){returndefault!;}else{ switch (a) { case 1 + 1: return (Is(8)?(2 + a):(2 - a)); case int x when (Is(9)?(x >= 3):Is(10)?(x <= 3):(x > 3)): goto case 1 + 1; default: return 0; } }}
            public int? Chain(string s) => (Is(11)?(s?.Trim().Length - 1):(s?.Trim().Length + 1));
            public string Chained(string s) => s?.Trim().ToUpper();
            public void Void(int a) => _n = (Is(12)?(a - 1):(a + 1));
            public void Call(int a) => Change((Is(13)?(a + 1):(a - 1)));
            public Action<int> VoidLambda() => a => _n = (Is(14)?(a / 2):(a * 2));
            public Action Increment() => () => _n++;
            public async Task AsyncVoid(int a) => await Task.Delay((Is(15)?(a - 1):(a + 1)));
            public Func<Task> AsyncLambda(int a) => async () => await Task.Delay((Is(16)?(a - 1):(a + 1)));
            public int Property => (Is(17)?(_n - 1):(_n + 1));
            public int this[int i] => (Is(18)?(i + _n):(i - _n));
            public int Set { get => _n; set => _n = (Is(19)?(value - 1):(value + 1)); }
            private static int Change(int a) => a;
            public bool Is(object o) => (Is(20)?(o is not > 3):Is(21)?(o is >= 3):Is(22)?(o is <= 3):(o is > 3));
            public unsafe struct Buffer { public fixed int Data[2 * 4]; }
            public void Assign(int[] a, int i) {if(Is(23)){}else{ a[(Is(24)?(i - 1):(i + 1))] = (Is(25)?(i + 1):(i - 1)); (a[0], a[1]) = ((Is(26)?(a[1] - 1):(a[1] + 1)), a[0]); }}
            public int By(ref int a) => (Is(27)?(Interlocked.Increment(ref a) - 1):(Interlocked.Increment(ref a) + 1));
            public void Loop(int n) {if(Is(28)){}else{ for (n++; (Is(29)?(true):Is(30)?(false):Is(31)?(!(n < 3)):Is(32)?(n <= 3):Is(33)?(n >= 3):(n < 3)); Change(n), Interlocked.Increment(ref _n), GC.Collect()) { } }}
        }
        """);

    [Fact]
    public void Synchronization_and_slowed_bodies() => MutantList.CheckPlaced(
        """
        using System.Threading;
        public class C
        {
            private int _n;
            private readonly object _gate = new();
            public void Post() => Interlocked.Increment(ref _n);
            public int Read() { lock (_gate) { return _n; } }
            public int Slow(int a)
            {
                int total = 0;
                for (int i = 0; i < a; i++) { total += i; }
                return total;
            }
        }
        """,
        ["property.parallel.*", "property.performance.*"],
        """
        using System.Threading;
        public class C
        {
            private int _n;
            private readonly object _gate = new();
            public void Post() => Discard((Is(1)?(PropertyMutants.Increment(ref _n)):(Interlocked.Increment(ref _n))));
            public int Read() {if(Is(2)){returndefault!;}else{ lock (_gate) { return _n; } }}
            public int Slow(int a)
            {if(Is(3)){returndefault!;}else{using(PropertyMutants.Slow(Is(4))){
                int total = 0;
                for (int i = 0; (Is(5)?(true):Is(6)?(false):Is(7)?(!(i < a)):Is(8)?(i <= a):Is(9)?(i >= a):(i < a)); Discard((Is(10)?(i--):(i++)))) { if(Is(11)){}elseif(Is(12)){total -= i;}else{total += i;} }
                return total;
            }}}
        }
        """);

    /// <summary>A compile error is blamed on the mutants that the nearest site names.</summary>
    [Fact]
    public void Every_kind_of_site_names_its_mutants()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        CSharpMutationResult result = TestCompiler.Mutate(
            """
            public static class C
            {
                public static int M(string s, int a)
                {
                    if (int.TryParse(s, out int n) && a > 2)
                    {
                        a += n;
                    }

                    return a - 1;
                }
            }
            """);

        IEnumerable<int> named = result.Compilation.SyntaxTrees.SelectMany(t => t.GetRoot(token).GetAnnotatedNodes(Placement.MutantPlacer.SiteAnnotationKind))
            .SelectMany(n => n.GetAnnotations(Placement.MutantPlacer.SiteAnnotationKind)).SelectMany(a => Placement.MutantPlacer.ParseIds(a.Data!));

        named.Order().ShouldBe(result.Mutants.Select(m => m.Id));
    }
}

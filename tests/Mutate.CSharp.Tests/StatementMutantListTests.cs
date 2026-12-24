namespace MutateNet.CSharp.Tests;

/// <summary>What the statement, condition, block, pattern and initializer mutators make of every form they handle, and of the forms they leave alone.</summary>
public sealed class StatementMutantListTests
{
    [Fact]
    public void Statements_that_can_go() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        using System.Diagnostics;
        using System.Diagnostics.CodeAnalysis;
        using System.Threading.Tasks;
        public partial class C
        {
            private int _n;
            private int[] _items = [];
            private C? _next;
            private int P { get; set; }

            [DoesNotReturn]
            private static void Fail() => throw new Exception();
            partial void Hook();
            partial void Done();
            partial void Done() { }
            private int Next() => ++_n;
            [Conditional("DEBUG")]
            private void Log() { }

            public void Removed(int a, List<int> list)
            {
                Fail();
                Hook();
                Done();
                Log();
                Next();
                list.Add(a);
                _n = a;
                P = a;
                _items[0] = a;
                a = 2;
                _next?.Next();
                new C();
                _ = Next();
            }

            public void Kept(out int r, ref int q, dynamic d)
            {
                int unset;
                unset = 1;
                int set = 0;
                set = 2;
                r = 1;
                q = 1;
                (int x, int y) = (1, 2);
                (x, y) = (y, x);
                d.Call();
                d.Name = 1;
                foreach (int item in _items)
                {
                    int other = item;
                }
                Console.Write(unset + set + x);
            }
        }
        """,
        ["statement."],
        [],
        """
        statement.remove-void-call: Done(); => { }
        statement.remove-void-call: Log(); => { }
        statement.remove-expression: Next(); => { }
        statement.remove-void-call: list.Add(a); => { }
        statement.remove-expression: _n = a; => { }
        statement.remove-expression: P = a; => { }
        statement.remove-expression: a = 2; => { }
        statement.remove-expression: _next?.Next(); => { }
        statement.remove-expression: new C(); => { }
        statement.remove-expression: _ = Next(); => { }
        statement.remove-expression: set = 2; => { }
        statement.remove-expression: q = 1; => { }
        statement.remove-void-call: Console.Write(unset + set + x); => { }
        """);

    [Fact]
    public void Jumps() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        public static class C
        {
            public static void Returns(int a)
            {
                if (a > 1)
                {
                    return;
                }

                Console.Write(1);
                Action act = () => { if (a > 2) { return; } Console.Write(2); };
                act();
                return;
            }

            public static int Throws(int a)
            {
                if (a == 1) throw new Exception("a");
                if (a == 2) { throw new Exception("b"); }
                if (a == 3) { a++; } else { throw new Exception("c"); }
                if (a == 4) { return 1; } else { throw new Exception("d"); }
            }

            public static void Loops(int[] xs, int a)
            {
                foreach (int x in xs)
                {
                    if (x == 1) { break; }
                    if (x == 2) { continue; }
                    switch (x) { case 3: break; default: continue; }
                    Console.Write(x);
                    if (x == 4) { continue; }
                }

                while (a > 0) { a--; continue; }
                while (a < 0) continue;
                do { if (a == 5) break; continue; } while (a > 1);
                for (int i = 0; i < 3; i++) { if (i == a) continue; Console.Write(i); }
                foreach ((int p, int q) in new[] { (1, 2) }) { if (p == a) continue; Console.Write(q); }
            }

            public static int Endless(int a)
            {
                while (true) { if (a++ > 5) { break; } a++; break; }
                do { if (a++ > 5) break; a++; } while (true);
                for (; ; ) { if (a++ > 5) break; }
                for (; true; ) { a++; break; }
                while (true) { a++; return a; }
            }

            public static IEnumerable<int> Yields(int a)
            {
                yield return 1;
                if (a > 1) { yield break; }
                if (a > 2) { throw new Exception("e"); }
                yield return 2;
                yield break;
            }

            public static void Gotos(int a)
            {
                again:
                if (a > 1) { a--; goto again; }
                switch (a) { case 1: goto case 2; case 2: goto default; default: break; }
                if (a < 0) goto end;
                Console.Write(a);
                end:
                Console.Write(a);
            }

            public static int GotoAtTheEnd(int a)
            {
                again:
                if (a++ > 5) return a;
                goto again;
            }
        }
        """,
        ["statement.remove-return", "statement.remove-throw", "statement.remove-break", "statement.remove-continue", "statement.remove-yield", "statement.remove-goto", "statement.break", "statement.continue"],
        [],
        """
        statement.remove-return: return; => { }
        statement.remove-return: return; => { }
        statement.remove-throw: throw new Exception("a"); => { }
        statement.remove-throw: throw new Exception("b"); => { }
        statement.remove-throw: throw new Exception("c"); => { }
        statement.break-to-continue: break; => continue;
        statement.remove-break: break; => { }
        statement.continue-to-break: continue; => break;
        statement.remove-continue: continue; => { }
        statement.continue-to-break: continue; => break;
        statement.continue-to-break: continue; => break;
        statement.continue-to-break: continue; => break;
        statement.continue-to-break: continue; => break;
        statement.break-to-continue: break; => continue;
        statement.remove-break: break; => { }
        statement.continue-to-break: continue; => break;
        statement.continue-to-break: continue; => break;
        statement.remove-continue: continue; => { }
        statement.continue-to-break: continue; => break;
        statement.remove-continue: continue; => { }
        statement.break-to-continue: break; => continue;
        statement.remove-break: break; => { }
        statement.break-to-continue: break; => continue;
        statement.break-to-continue: break; => continue;
        statement.remove-break: break; => { }
        statement.break-to-continue: break; => continue;
        statement.remove-break: break; => { }
        statement.break-to-continue: break; => continue;
        statement.remove-yield-return: yield return 1; => { }
        statement.remove-yield-break: yield break; => { }
        statement.remove-throw: throw new Exception("e"); => { }
        statement.remove-yield-return: yield return 2; => { }
        statement.remove-goto: goto again; => { }
        statement.remove-goto: goto end; => { }
        """);

    [Fact]
    public void Jumps_whose_removal_must_keep_the_flow_valid() => MutantList.Check(
        """
        using System;
        using System.Threading.Tasks;
        public class C
        {
            private readonly object _gate = new();
            public C(int a) { if (a > 0) { Console.Write(1); } else { throw new Exception("ctor"); } }
            public int P { get => 1; set { if (value > 1) { return; } else { Console.Write(2); } } }
            public int Get { get { if (_gate is null) { Console.Write(3); } else { throw new Exception("getter"); } return 1; } }

            public async Task Async(int a) { await Task.Yield(); if (a > 0) { return; } else { return; } }
            public async Task<int> AsyncValue(int a) { await Task.Yield(); if (a > 0) { return 1; } throw new Exception("async value"); }
            public Task NotAsync(int a) { if (a > 0) { return Task.CompletedTask; } throw new Exception("not async"); }

            public void OutParameter(int a, out int b) { if (a > 0) { b = 1; return; } b = 2; }
            public void OutLast(int a, out int b) { b = 1; try { Console.Write(a); throw new Exception("out"); } catch (InvalidOperationException) { } }

            public void Last(int a) { throw new Exception("void"); }
            public int LastValue(int a) { throw new Exception("value"); }

            public void Nested(int a)
            {
                try { throw new Exception("try"); } catch (Exception) { throw; } finally { Console.Write(a); }
            }

            public unsafe void Wrapped(int a, int[] xs)
            {
                using (new System.IO.MemoryStream()) { lock (_gate) { checked { unsafe { fixed (int* p = xs) { if (a == 0) { Console.Write(0); } throw new Exception("wrapped"); } } } } }
            }

            public void Labeled(int a)
            {
                if (a > 0) goto done;
                Console.Write(1);
                done: throw new Exception("labeled");
            }

            public void InIf(int a)
            {
                if (a > 0) { throw new Exception("one"); } else { throw new Exception("two"); }
            }

            public void InSwitch(int a)
            {
                switch (a) { case 1: throw new Exception("section"); default: { if (a > 2) { return; } break; } }
                void Local(int b) { if (b > 0) { return; } Console.Write(b); }
                Local(a);
            }

            public int Dead(int a)
            {
                { return a; }
            }

            public void Unreachable() { return; Console.Write(1); }
            public void Trailing() { Console.Write(1); return; }
            public void Section(int a) { switch (a) { case 1: return; default: Console.Write(a); break; } }
            public void GotoCase(int a) { switch (a) { case 1: if (P > 1) { goto case 2; } break; case 2: break; } }

            public void DoLoop(int a) { do { throw new Exception("do"); } while (a > 1); }
            public void EndlessDo(int a) { do { throw new Exception("endless do"); } while (true); }
            public void ForLoop(int a) { for (; a > 1; ) { throw new Exception("for"); } }
            public void EndlessFor(int a) { for (; ; ) { throw new Exception("endless for"); } }
            public void TrueFor(int a) { for (; true; ) { throw new Exception("true for"); } }
        }
        """,
        ["statement.remove-return", "statement.remove-throw", "statement.remove-goto"],
        [],
        """
        statement.remove-throw: throw new Exception("ctor"); => { }
        statement.remove-throw: throw new Exception("getter"); => { }
        statement.remove-return: return; => { }
        statement.remove-throw: throw new Exception("void"); => { }
        statement.remove-throw: throw new Exception("try"); => { }
        statement.remove-throw: throw; => { }
        statement.remove-throw: throw new Exception("wrapped"); => { }
        statement.remove-goto: goto done; => { }
        statement.remove-throw: throw new Exception("labeled"); => { }
        statement.remove-return: return; => { }
        statement.remove-return: return; => { }
        statement.remove-throw: throw new Exception("do"); => { }
        statement.remove-throw: throw new Exception("for"); => { }
        """);

    [Fact]
    public void Conditions() => MutantList.Check(
        """
        using System.Data.SqlTypes;
        public static class C
        {
            public static int M(int a, bool f, SqlBoolean own)
            {
                if (a > 1) { a++; }
                if (f) a--;
                if (!f) a--;
                if (own) a--;
                while (a > 2) a--;
                do a--; while (a > 3);
                for (; a > 4; ) a--;
                for (; ; ) break;
                while (true) break;
                return a > 5 ? 1 : 2;
            }
        }
        """,
        ["conditional."],
        [],
        """
        conditional.to-true: a > 1 => true
        conditional.to-false: a > 1 => false
        conditional.negate: a > 1 => !(a > 1)
        conditional.to-true: f => true
        conditional.to-false: f => false
        conditional.negate: f => !(f)
        conditional.to-true: !f => true
        conditional.to-false: !f => false
        conditional.to-true: a > 2 => true
        conditional.to-false: a > 2 => false
        conditional.negate: a > 2 => !(a > 2)
        conditional.to-true: a > 3 => true
        conditional.to-false: a > 3 => false
        conditional.negate: a > 3 => !(a > 3)
        conditional.to-true: a > 4 => true
        conditional.to-false: a > 4 => false
        conditional.negate: a > 4 => !(a > 4)
        conditional.to-true: a > 5 => true
        conditional.to-false: a > 5 => false
        conditional.negate: a > 5 => !(a > 5)
        """);

    [Fact]
    public void Bodies_of_members() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        public class C
        {
            static C() { Console.Write(1); }
            public C(int a) { Console.Write(a); }
            ~C() { Console.Write(2); }
            public int P { get { return 1; } set { Console.Write(value); } }
            public static C operator +(C a, C b) { return a; }
            public void Empty() { }
            public void Void() { Console.Write(3); }
            public string Value() { return "v"; }
            public ref int Ref(int[] xs) { return ref xs[0]; }
            public ref readonly int RefReadonly(int[] xs) { return ref xs[0]; }
            public bool Out(out int a) { a = 1; return true; }
            public async Task Plain() { await Task.Yield(); }
            public async ValueTask PlainValue() { await Task.Yield(); }
            public async Task<int> Number() { await Task.Yield(); return 1; }
            public async void Fire() { await Task.Yield(); }
            public Task NotAsync() { return Task.CompletedTask; }
            public IEnumerable<int> Iterator() { yield return 1; }
            public async IAsyncEnumerable<int> AsyncIterator() { await Task.Yield(); yield return 1; }
            public IEnumerable<int> NotAnIterator()
            {
                return Local();
                IEnumerable<int> Local() { yield return 2; }
            }
            public Action Lambda() { return () => { Console.Write(4); }; }
            public Func<int> Values() => () => { return 5; };
        }
        """,
        ["block."],
        [],
        """
        block.remove: { Console.Write(a); } => { }
        block.remove: { return 1; } => { return default!; }
        block.remove: { Console.Write(value); } => { }
        block.remove: { return a; } => { return default!; }
        block.remove: { Console.Write(3); } => { }
        block.remove: { return "v"; } => { return default!; }
        block.remove: { await Task.Yield(); } => { }
        block.remove: { await Task.Yield(); } => { }
        block.remove: { await Task.Yield(); return 1; } => { return default!; }
        block.remove: { await Task.Yield(); } => { }
        block.remove: { return Task.CompletedTask; } => { return default!; }
        block.remove: { yield return 1; } => { yield break; }
        block.remove: { await Task.Yield(); yield return 1; } => { yield break; }
        block.remove: { return Local(); IEnumerable<int> Local() { yield return 2; } } => { return default!; }
        block.remove: { yield return 2; } => { yield break; }
        block.remove: { return () => { Console.Write(4); }; } => { return default!; }
        """);

    [Fact]
    public void Bodies_of_statements() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        public static class C
        {
            private static readonly object s_gate = new();

            public static IEnumerable<int> M(int a, int[] xs)
            {
                if (a == 0) { } else { Two(); Two(); }
                if (a == 1) { One(); }
                if (a == 2) { yield break; }
                if (a == 3) { yield return 1; }
                if (a == 4) { int local = a; }
                while (a > 5) { One(); a--; }
                do { One(); a--; } while (a > 6);
                for (int i = 0; i < 1; i++) { One(); a--; }
                foreach (int x in xs) { One(); a--; }
                foreach ((int p, int q) in new[] { (1, 2) }) { One(); a--; }
                using (new System.IO.MemoryStream()) { One(); a--; }
                lock (s_gate) { One(); a--; }
                try { One(); a--; } finally { One(); a--; }
                checked { One(); a--; }
                { One(); a--; }
            }

            public static int N(int a)
            {
                try { One(); return 1; } catch (Exception) { One(); a--; }
                if (a == 1) { return 2; }
                if (a == 2) { One(); return 3; }
                if (a == 3) { return 4; } else { One(); return 5; }
            }

            public static int Assigned(int a)
            {
                int b;
                if (a > 0) { b = 1; a++; } else { b = 2; a--; }
                return b;
            }

            private static void One() { }
            private static void Two() { }
        }
        """,
        ["block."],
        [],
        """
        block.remove: { if (a == 0) { } else { Two(); Two(); } if (a == 1) { One(); } if (a == 2) { yield break; } if (a == 3) { yield return 1; } if (a == 4) { int local = a; } while (a > 5) { One(); a--; } do { One(); a--; } while (a > 6); for (int i = 0; i < 1; i++) { One(); a--; } foreach (int x in xs) { One(); a--; } foreach ((int p, int q) in new[] { (1, 2) }) { One(); a--; } using (new System.IO.MemoryStream()) { One(); a--; } lock (s_gate) { One(); a--; } try { One(); a--; } finally { One(); a--; } checked { One(); a--; } { One(); a--; } } => { yield break; }
        block.remove: { Two(); Two(); } => { }
        block.remove: { int local = a; } => { }
        block.remove: { One(); a--; } => { }
        block.remove: { One(); a--; } => { }
        block.remove: { One(); a--; } => { }
        block.remove: { One(); a--; } => { }
        block.remove: { One(); a--; } => { }
        block.remove: { One(); a--; } => { }
        block.remove: { One(); a--; } => { }
        block.remove: { One(); a--; } => { }
        block.remove: { One(); a--; } => { }
        block.remove: { try { One(); return 1; } catch (Exception) { One(); a--; } if (a == 1) { return 2; } if (a == 2) { One(); return 3; } if (a == 3) { return 4; } else { One(); return 5; } } => { return default!; }
        block.remove: { One(); a--; } => { }
        block.remove: { return 2; } => { }
        block.remove: { One(); return 3; } => { }
        block.remove: { int b; if (a > 0) { b = 1; a++; } else { b = 2; a--; } return b; } => { return default!; }
        block.remove: { b = 1; a++; } => { } [CS0165]
        block.remove: { b = 2; a--; } => { } [CS0165]
        """);

    [Fact]
    public void Patterns() => MutantList.Check(
        """
        using System;
        using System.IO;
        public static class C
        {
            public static bool Is(object o, int a, string s)
            {
                bool r = o is string;
                r = o is not string;
                r = o is null;
                r = o is not null;
                r = o is not (null or "x");
                r = a is 1 or 2;
                r = (a is (1 or 2));
                r = a is > 1 and < 9;
                r = a is >= 1 and <= 9;
                r = a is < 1 or > 9;
                r = a is (< 1 or > 9) and not 0;
                r = a is (1 or 2) and not 0;
                r = a is var _;
                r = o is IOException or ArgumentException;
                r = o is int or > 3;
                r = o is string { Length: > 1 };
                r = s is { Length: 1 or 2 };
                r = s is { Length: 1 } or { Length: 2 };
                r = s is { Length: > 1 } or "";
                r = s is "" or { Length: > 1 };
                r = a is (< 1 or 5) or > 9;
                r = a is ((1)) or > 9;
                return r;
            }

            public static int Expression(int a) => a switch { < 0 => 1, 1 or 2 => 2, >= 5 and <= 9 => 3, _ => 4 };

            public static int Statement(object o)
            {
                switch (o)
                {
                    case int and > 3: return 1;
                    case 1: return 2;
                    case string { Length: < 2 or > 5 }: return 3;
                    default: return 4;
                }
            }

            public static int Declares(object o)
            {
                if (o is string text) { return text.Length; }
                return o is int n && n > 1 ? n : 0;
            }
        }
        """,
        ["pattern."],
        [],
        """
        pattern.remove-not: o is not string => o is string
        pattern.negate: o is null => o is not null
        pattern.remove-not: o is not null => o is null
        pattern.remove-not: o is not (null or "x") => o is null or "x"
        pattern.or-to-and: o is not (null or "x") => o is not (null and "x")
        pattern.negate: a is 1 or 2 => a is not (1 or 2)
        pattern.negate: a is (1 or 2) => a is not (1 or 2)
        pattern.negate: a is > 1 and < 9 => a is not (> 1 and < 9)
        pattern.and-to-or: a is > 1 and < 9 => a is> 1 or < 9
        pattern.gt-to-ge: a is > 1 and < 9 => a is >= 1 and < 9
        pattern.gt-to-le: a is > 1 and < 9 => a is <= 1 and < 9
        pattern.lt-to-le: a is > 1 and < 9 => a is> 1 and <= 9
        pattern.lt-to-ge: a is > 1 and < 9 => a is> 1 and >= 9
        pattern.negate: a is >= 1 and <= 9 => a is not (>= 1 and <= 9)
        pattern.and-to-or: a is >= 1 and <= 9 => a is >= 1 or <= 9
        pattern.ge-to-gt: a is >= 1 and <= 9 => a is> 1 and <= 9
        pattern.ge-to-lt: a is >= 1 and <= 9 => a is < 1 and <= 9
        pattern.le-to-lt: a is >= 1 and <= 9 => a is >= 1 and < 9
        pattern.le-to-gt: a is >= 1 and <= 9 => a is >= 1 and > 9
        pattern.negate: a is < 1 or > 9 => a is not (< 1 or > 9)
        pattern.or-to-and: a is < 1 or > 9 => a is < 1 and > 9 [CS8518]
        pattern.lt-to-le: a is < 1 or > 9 => a is <= 1 or > 9
        pattern.lt-to-ge: a is < 1 or > 9 => a is >= 1 or > 9
        pattern.gt-to-ge: a is < 1 or > 9 => a is < 1 or >= 9
        pattern.gt-to-le: a is < 1 or > 9 => a is < 1 or <= 9
        pattern.negate: a is (< 1 or > 9) and not 0 => a is not ((< 1 or > 9) and not 0)
        pattern.and-to-or: a is (< 1 or > 9) and not 0 => a is (< 1 or > 9) or not 0
        pattern.or-to-and: a is (< 1 or > 9) and not 0 => a is (< 1 and > 9) and not 0 [CS8518]
        pattern.lt-to-le: a is (< 1 or > 9) and not 0 => a is (<= 1 or > 9) and not 0
        pattern.lt-to-ge: a is (< 1 or > 9) and not 0 => a is (>= 1 or > 9) and not 0
        pattern.gt-to-ge: a is (< 1 or > 9) and not 0 => a is (< 1 or >= 9) and not 0
        pattern.gt-to-le: a is (< 1 or > 9) and not 0 => a is (< 1 or <= 9) and not 0
        pattern.negate: a is (1 or 2) and not 0 => a is not ((1 or 2) and not 0)
        pattern.and-to-or: a is (1 or 2) and not 0 => a is (1 or 2) or not 0
        pattern.or-to-and: a is (1 or 2) and not 0 => a is (1 and 2) and not 0 [CS8518]
        pattern.negate: o is IOException or ArgumentException => o is not (IOException or ArgumentException)
        pattern.negate: o is int or > 3 => o is not (int or > 3)
        pattern.gt-to-ge: o is int or > 3 => o is int or >= 3
        pattern.gt-to-le: o is int or > 3 => o is int or <= 3
        pattern.negate: o is string { Length: > 1 } => o is not string { Length: > 1 }
        pattern.gt-to-ge: o is string { Length: > 1 } => o is string { Length: >= 1 }
        pattern.gt-to-le: o is string { Length: > 1 } => o is string { Length: <= 1 }
        pattern.negate: s is { Length: 1 or 2 } => s is not { Length: 1 or 2 }
        pattern.or-to-and: s is { Length: 1 or 2 } => s is { Length: 1 and 2 } [CS8518]
        pattern.negate: s is { Length: 1 } or { Length: 2 } => s is not ({ Length: 1 } or { Length: 2 })
        pattern.or-to-and: s is { Length: 1 } or { Length: 2 } => s is { Length: 1 } and { Length: 2 } [CS8518]
        pattern.negate: s is { Length: > 1 } or "" => s is not ({ Length: > 1 } or "")
        pattern.gt-to-ge: s is { Length: > 1 } or "" => s is { Length: >= 1 } or ""
        pattern.gt-to-le: s is { Length: > 1 } or "" => s is { Length: <= 1 } or ""
        pattern.negate: s is "" or { Length: > 1 } => s is not ("" or { Length: > 1 })
        pattern.gt-to-ge: s is "" or { Length: > 1 } => s is "" or { Length: >= 1 }
        pattern.gt-to-le: s is "" or { Length: > 1 } => s is "" or { Length: <= 1 }
        pattern.negate: a is (< 1 or 5) or > 9 => a is not ((< 1 or 5) or > 9)
        pattern.or-to-and: a is (< 1 or 5) or > 9 => a is (< 1 and 5) or > 9
        pattern.lt-to-le: a is (< 1 or 5) or > 9 => a is (<= 1 or 5) or > 9
        pattern.lt-to-ge: a is (< 1 or 5) or > 9 => a is (>= 1 or 5) or > 9
        pattern.gt-to-ge: a is (< 1 or 5) or > 9 => a is (< 1 or 5) or >= 9
        pattern.gt-to-le: a is (< 1 or 5) or > 9 => a is (< 1 or 5) or <= 9
        pattern.negate: a is ((1)) or > 9 => a is not (((1)) or > 9)
        pattern.gt-to-ge: a is ((1)) or > 9 => a is ((1)) or >= 9
        pattern.gt-to-le: a is ((1)) or > 9 => a is ((1)) or <= 9
        pattern.lt-to-le: a switch { < 0 => 1, 1 or 2 => 2, >= 5 and <= 9 => 3, _ => 4 } => a switch { <= 0 => 1, 1 or 2 => 2, >= 5 and <= 9 => 3, _ => 4 }
        pattern.lt-to-ge: a switch { < 0 => 1, 1 or 2 => 2, >= 5 and <= 9 => 3, _ => 4 } => a switch { >= 0 => 1, 1 or 2 => 2, >= 5 and <= 9 => 3, _ => 4 } [CS8510]
        pattern.and-to-or: a switch { < 0 => 1, 1 or 2 => 2, >= 5 and <= 9 => 3, _ => 4 } => a switch { < 0 => 1, 1 or 2 => 2, >= 5 or <= 9 => 3, _ => 4 } [CS8510]
        pattern.ge-to-gt: a switch { < 0 => 1, 1 or 2 => 2, >= 5 and <= 9 => 3, _ => 4 } => a switch { < 0 => 1, 1 or 2 => 2, > 5 and <= 9 => 3, _ => 4 }
        pattern.ge-to-lt: a switch { < 0 => 1, 1 or 2 => 2, >= 5 and <= 9 => 3, _ => 4 } => a switch { < 0 => 1, 1 or 2 => 2, < 5 and <= 9 => 3, _ => 4 }
        pattern.le-to-lt: a switch { < 0 => 1, 1 or 2 => 2, >= 5 and <= 9 => 3, _ => 4 } => a switch { < 0 => 1, 1 or 2 => 2, >= 5 and < 9 => 3, _ => 4 }
        pattern.le-to-gt: a switch { < 0 => 1, 1 or 2 => 2, >= 5 and <= 9 => 3, _ => 4 } => a switch { < 0 => 1, 1 or 2 => 2, >= 5 and > 9 => 3, _ => 4 }
        pattern.and-to-or: switch (o) { case int and > 3: return 1; case 1: return 2; case string { Length: < 2 or > 5 }: return 3; default: return 4; } => switch (o) { case int or > 3: return 1; case 1: return 2; case string { Length: < 2 or > 5 }: return 3; default: return 4; } [CS8120]
        pattern.gt-to-ge: switch (o) { case int and > 3: return 1; case 1: return 2; case string { Length: < 2 or > 5 }: return 3; default: return 4; } => switch (o) { case int and >= 3: return 1; case 1: return 2; case string { Length: < 2 or > 5 }: return 3; default: return 4; }
        pattern.gt-to-le: switch (o) { case int and > 3: return 1; case 1: return 2; case string { Length: < 2 or > 5 }: return 3; default: return 4; } => switch (o) { case int and <= 3: return 1; case 1: return 2; case string { Length: < 2 or > 5 }: return 3; default: return 4; } [CS8120]
        pattern.or-to-and: switch (o) { case int and > 3: return 1; case 1: return 2; case string { Length: < 2 or > 5 }: return 3; default: return 4; } => switch (o) { case int and > 3: return 1; case 1: return 2; case string { Length: < 2 and > 5 }: return 3; default: return 4; } [CS8120]
        pattern.lt-to-le: switch (o) { case int and > 3: return 1; case 1: return 2; case string { Length: < 2 or > 5 }: return 3; default: return 4; } => switch (o) { case int and > 3: return 1; case 1: return 2; case string { Length: <= 2 or > 5 }: return 3; default: return 4; }
        pattern.lt-to-ge: switch (o) { case int and > 3: return 1; case 1: return 2; case string { Length: < 2 or > 5 }: return 3; default: return 4; } => switch (o) { case int and > 3: return 1; case 1: return 2; case string { Length: >= 2 or > 5 }: return 3; default: return 4; }
        pattern.gt-to-ge: switch (o) { case int and > 3: return 1; case 1: return 2; case string { Length: < 2 or > 5 }: return 3; default: return 4; } => switch (o) { case int and > 3: return 1; case 1: return 2; case string { Length: < 2 or >= 5 }: return 3; default: return 4; }
        pattern.gt-to-le: switch (o) { case int and > 3: return 1; case 1: return 2; case string { Length: < 2 or > 5 }: return 3; default: return 4; } => switch (o) { case int and > 3: return 1; case 1: return 2; case string { Length: < 2 or <= 5 }: return 3; default: return 4; }
        """);

    [Fact]
    public void Initializers_and_collection_expressions() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        using System.Collections.Immutable;
        public class Item { public int A { get; set; } public Item? Next { get; set; } }
        public class Needs { public required int A { get; set; } }
        public class NeedsField { public required int A; }
        public class Derived : Needs { public int B { get; set; } [System.Diagnostics.CodeAnalysis.SetsRequiredMembers] public Derived() { } }
        public static class C
        {
            public static object[] M()
            {
                var a = new Item { A = 1 };
                Item b = new() { A = 2 };
                var c = new Item { };
                var d = new Item();
                var e = new Needs { A = 3 };
                var e2 = new NeedsField { A = 3 };
                var e3 = new Derived { A = 3, B = 4 };
                var f = new List<int> { 4 };
                List<int> g = new() { 5 };
                var h = new int[] { 6 };
                var i = new int[1] { 7 };
                var j = new int[,] { { 8 } };
                var k = new int[] { };
                var l = new int[9];
                var m = new[] { 10 };
                var m2 = new int[][] { new int[] { 1 } };
                var m3 = new int[1][] { new int[] { 2 } };
                return [a, b, c, d, e, e2, e3, f, g, h, i, j, k, l, m, m2, m3];
            }

            public static void N(int x)
            {
                int[] a = [1, x];
                int[] b = [];
                List<string> c = ["x"];
                List<string>? d = [];
                IReadOnlyList<int> e = [];
                Dictionary<string, int> f = [];
                IDictionary<string, int> g = new Dictionary<string, int>();
                ImmutableArray<int> h = [];
                Span<int> i = [1];
                ReadOnlySpan<int> j = [];
                int[][] k = [[1], []];
                SortedDictionary<int, int> l = [];
                Take([2]);
                string[]? o = x > 0 ? ["y"] : [];
            }

            private static void Take<T>(T[] items) { }
        }
        """,
        ["initializer."],
        [],
        """
        initializer.object-to-empty: new Item { A = 1 } => new Item { }
        initializer.object-to-empty: new() { A = 2 } => new() { }
        initializer.collection-to-empty: new List<int> { 4 } => new List<int> { }
        initializer.collection-to-empty: new() { 5 } => new() { }
        initializer.array-to-empty: new int[] { 6 } => new int[] { }
        initializer.array-to-empty: new int[,] { { 8 } } => new int[, ] { }
        initializer.array-to-empty: new int[][] { new int[] { 1 } } => new int[][] { }
        initializer.array-to-empty: new int[] { 1 } => new int[] { }
        initializer.array-to-empty: new int[] { 2 } => new int[] { }
        initializer.collection-expression-to-empty: [a, b, c, d, e, e2, e3, f, g, h, i, j, k, l, m, m2, m3] => (object[])[]
        initializer.collection-expression-to-empty: [1, x] => (int[])[]
        initializer.empty-collection-expression-to-default: [] => (int[])[default ]
        initializer.collection-expression-to-empty: ["x"] => (global::System.Collections.Generic.List<string>)[]
        initializer.empty-collection-expression-to-default: [] => (global::System.Collections.Generic.List<string>)[default ]
        initializer.empty-collection-expression-to-default: [] => (global::System.Collections.Generic.IReadOnlyList<int>)[default ]
        initializer.empty-collection-expression-to-default: [] => (global::System.Collections.Immutable.ImmutableArray<int>)[default ]
        initializer.collection-expression-to-empty: [[1], []] => (int[][])[]
        initializer.collection-expression-to-empty: [1] => (int[])[]
        initializer.empty-collection-expression-to-default: [] => (int[])[default ]
        initializer.collection-expression-to-empty: [2] => (int[])[]
        initializer.collection-expression-to-empty: ["y"] => (string[])[]
        initializer.empty-collection-expression-to-default: [] => (string[])[default ]
        """);
}

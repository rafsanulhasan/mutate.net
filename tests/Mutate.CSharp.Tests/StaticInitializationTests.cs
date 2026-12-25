using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>Mutants in code that runs once per process are flagged so the runner gives them a fresh host.</summary>
public sealed class StaticInitializationTests
{
    private const string Source = """
        using System;
        using System.Runtime.CompilerServices;

        public static class S
        {
            public static readonly int Field = 1 + 2;
            public static int Property { get; } = 3 + 4;
            public static readonly Func<int, int> Lambda = x => x + 5;
            private static int s_fromConstructor;

            static S()
            {
                s_fromConstructor = 6 + 7;
            }

            public static int Method(int a) => a + 8 + s_fromConstructor;

            [ModuleInitializer]
            internal static void Init()
            {
                s_fromConstructor = 13 + 14;
                Func<int, int> later = y => y + 15;
            }
        }

        public sealed class I
        {
            public int Field = 9 + 10;

            public I()
            {
                Field = 11 + 12;
            }
        }
        """;

    [Theory]
    [InlineData("1 + 2", true)]
    [InlineData("3 + 4", true)]
    [InlineData("6 + 7", true)]
    [InlineData("x + 5", false)]
    [InlineData("a + 8", false)]
    [InlineData("9 + 10", false)]
    [InlineData("11 + 12", false)]
    [InlineData("13 + 14", true)]
    [InlineData("y + 15", false)]
    public void Only_static_constructors_static_initializers_and_module_initializers_run_once_per_process(string original, bool once)
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);

        Assert.All(
            result.Mutants.Where(m => m.OriginalText == original),
            m =>
            {
                Assert.Equal(once, m.RunsOncePerProcess);
                Assert.Equal(once, m.Static);
            });
        Assert.Contains(result.Mutants, m => m.OriginalText == original);
    }

    [Theory]
    [InlineData("s_t ??= Load();", "s_t ??= Load();", true)]
    [InlineData("C.s_t ??= Load();", "C.s_t ??= Load();", true)]
    [InlineData("if (s_t == null) { s_t = Load(); }", "s_t == null", true)]
    [InlineData("if (s_t == null || a > 3) { s_t = Load(); }", "a > 3", true)]
    [InlineData("if (!s_done) { Load(); s_done = true; }", "!s_done", true)]
    [InlineData("var x = s_t ?? (s_t = Load());", "s_t ?? (s_t = Load())", true)]
    [InlineData("if (a > 1) { s_t ??= Load(); }", "a > 1", false)]
    [InlineData("if (a > 1) { s_t = Load(); }", "a > 1", false)]
    [InlineData("if (s_t == null) { a = a + 1; }", "s_t == null", false)]
    [InlineData("s_t ??= Load(); a = a + 1;", "a + 1", false)]
    [InlineData("m_t ??= Load();", "m_t ??= Load();", false)]
    [InlineData("string t = null; t ??= Load();", "t ??= Load();", false)]
    public void A_mutant_that_keeps_a_static_field_from_being_filled_needs_a_fresh_host(string statements, string original, bool fresh)
    {
        CSharpMutationResult result = TestCompiler.Mutate($$"""
            public class C
            {
                private static string s_t;
                private static bool s_done;
                private string m_t;

                public string M(int a)
                {
                    {{statements}}
                    return s_t + m_t + a + s_done;
                }

                private static string Load() => "x";
            }
            """);

        Mutant[] mutants = [.. result.Mutants.Where(m => m.OriginalText == original)];
        Assert.NotEmpty(mutants);
        Assert.All(mutants, m => Assert.Equal((fresh, false), (m.NeedsFreshHost, m.Static)));
    }

    [Theory]
    // Ask, then add.
    [InlineData("if (!s_cache.TryGetValue(a, out var v)) { v = Load(); s_cache[a] = v; }", "!s_cache.TryGetValue(a, out var v)", true)]
    [InlineData("if (!s_cache.TryGetValue(a, out var v)) { v = Load(); s_cache.Add(a, v); }", "!s_cache.TryGetValue(a, out var v)", true)]
    [InlineData("if (!s_cache.ContainsKey(a) && b > 3) { s_cache.TryAdd(a, Load()); }", "b > 3", true)]
    [InlineData("if (s_cache.Count == 0) { s_cache[a] = Load(); }", "s_cache.Count == 0", true)]
    [InlineData("var x = s_cache.TryGetValue(a, out var v) || b > 3 ? v : (s_cache[a] = Load());", "b > 3", true)]
    [InlineData("if (b > 1) { if (!s_cache.ContainsKey(a)) { s_cache[a] = Load(); } }", "{ if (!s_cache.ContainsKey(a)) { s_cache[a] = Load(); } }", true)]
    [InlineData("if (!s_state.Items.Contains(a) || b > 3) { s_state.Items.Add(a); }", "b > 3", true)]
    // Leave when it is there, else go on.
    [InlineData("if (s_cache.TryGetValue(a, out var v) || b > 3) return v; v = Load(); s_cache[a] = v;", "b > 3", true)]
    [InlineData("if (s_t != null || b > 3) { return s_t; } s_t = Load();", "b > 3", true)]
    [InlineData("foreach (int i in new[] { a, b }) { if (s_seen.Contains(i) || b > 3) continue; s_seen.Add(i); }", "b > 3", true)]
    // Asked before, kept in a variable.
    [InlineData("bool has = s_cache.TryGetValue(a, out var v); if (!has || b > 3) { s_cache[a] = Load(); }", "b > 3", true)]
    [InlineData("var v = b > 3 ? null : s_cache.GetValueOrDefault(a); if (v == null) { v = Load(); s_cache[a] = v; }", "b > 3", true)]
    [InlineData("if (!s_lists[a].Contains(b) || b > 3) { s_lists[a].Add(b); }", "b > 3", true)]
    // One call that does both.
    [InlineData("var v = s_concurrent.GetOrAdd(a + 5, k => Load());", "a + 5", true)]
    [InlineData("s_concurrent.GetOrAdd(a, k => Load());", "s_concurrent.GetOrAdd(a, k => Load());", true)]
    [InlineData("s_weak.GetValue(b > 3 ? this : new C(), k => Load());", "b > 3", true)]
    [InlineData("System.Threading.LazyInitializer.EnsureInitialized(ref s_t, () => Load());", "System.Threading.LazyInitializer.EnsureInitialized(ref s_t, () => Load());", true)]
    [InlineData("if (s_seen.Add(a) || b > 3) { Load(); }", "b > 3", true)]
    [InlineData("if (System.Threading.Interlocked.Exchange(ref s_once, 1) == 0 || b > 3) { Load(); }", "b > 3", true)]
    // The code that adds the entry: the coverage pass sees that it runs once.
    [InlineData("if (!s_cache.TryGetValue(a, out var v)) { v = Load() + (b + 5); s_cache[a] = v; }", "b + 5", false)]
    [InlineData("s_concurrent.GetOrAdd(a, k => Load() + (b + 5));", "b + 5", false)]
    // The collection inside something else, and code in a local function.
    [InlineData("if (!s_cache!.ContainsKey(a) || b > 3) { ((Dictionary<int, string>)(s_cache!))[a] = Load(); }", "b > 3", true)]
    [InlineData("if (!s_state.Items.Contains(a) || b > 3) { (s_state!).Items.Add(a); }", "b > 3", true)]
    [InlineData("string Get() { if (!s_cache.ContainsKey(a) || b > 3) { s_cache[a] = Load(); } return s_cache[a]; } Get();", "b > 3", true)]
    // Not shared, another collection, or nothing added.
    [InlineData("var own = new Dictionary<int, string>(); if (!own.ContainsKey(a) || b > 3) { own[a] = Load(); }", "b > 3", false)]
    [InlineData("if (!m_cache.ContainsKey(a) || b > 3) { m_cache[a] = Load(); }", "b > 3", false)]
    [InlineData("var own = new List<int>(); if (s_seen.Contains(a) || b > 3) { own.Add(a); }", "b > 3", false)]
    [InlineData("if (s_cache.TryGetValue(a, out var v) || b > 3) { return v; }", "b > 3", false)]
    [InlineData("if (b > 3) { s_cache[a] = Load(); }", "b > 3", false)]
    [InlineData("if (b > 3) { return Load(); } if (!s_cache.ContainsKey(a)) { s_cache[a] = Load(); }", "b > 3", false)]
    public void So_does_one_that_keeps_an_entry_from_being_added(string statements, string original, bool fresh)
    {
        CSharpMutationResult result = TestCompiler.Mutate($$"""
            using System.Collections.Concurrent;
            using System.Collections.Generic;
            using System.Runtime.CompilerServices;

            public class State { public List<int> Items { get; } = new(); }

            public class C
            {
                private static readonly Dictionary<int, string> s_cache = new();
                private static readonly ConcurrentDictionary<int, string> s_concurrent = new();
                private static readonly ConditionalWeakTable<C, string> s_weak = new();
                private static readonly HashSet<int> s_seen = new();
                private static readonly State s_state = new();
                private static readonly List<int>[] s_lists = [new(), new()];
                private static string s_t;
                private static int s_once;
                private readonly Dictionary<int, string> m_cache = new();

                public string M(int a, int b)
                {
                    {{statements}}
                    return s_t + s_once;
                }

                private static string Load() => "x";
            }
            """);

        AssertFresh(result, original, fresh);
    }

    [Theory]
    [InlineData("return n => { if (!cache.TryGetValue(n, out var v) || n > 3) { v = load(n); cache[n] = v; } return v; };", true)]
    [InlineData("int n = 1; if (!cache.TryGetValue(n, out var v) || n > 3) { v = load(n); cache[n] = v; } return load;", false)]
    public void So_does_one_in_a_function_that_keeps_its_results(string statements, bool fresh)
    {
        CSharpMutationResult result = TestCompiler.Mutate($$"""
            using System;
            using System.Collections.Generic;

            public static class C
            {
                public static Func<int, string> Memoize(Func<int, string> load)
                {
                    var cache = new Dictionary<int, string>();
                    {{statements}}
                }
            }
            """);

        AssertFresh(result, "n > 3", fresh);
    }

    private static void AssertFresh(CSharpMutationResult result, string original, bool fresh)
    {
        Mutant[] mutants = [.. result.Mutants.Where(m => m.OriginalText == original)];
        Assert.NotEmpty(mutants);
        Assert.All(mutants, m => Assert.Equal((fresh, false), (m.NeedsFreshHost, m.Static)));
    }

    [Fact]
    public void Reading_a_private_field_covers_the_mutants_of_its_initializer()
    {
        CSharpMutationResult result = TestCompiler.Mutate("""
            using System;

            public static class C
            {
                private static readonly int s_limit = Math.Max(1 + 2, 2);

                public static int Limit() => s_limit;

                public static int Qualified(int a) => a < C.s_limit ? 1 : 0;

                public static int Nested() => Inner.Limit();

                private static class Inner
                {
                    private static readonly int s_own = Math.Max(3 + 4, 2);
                    public static int Limit() => s_limit;
                    public static int Own() => s_own;
                }

                public static int Other() => 4;
            }
            """);
        Mutant[] mutants = [.. result.Mutants.Where(m => m.OriginalText == "1 + 2")];
        Assert.NotEmpty(mutants);
        Assert.All(mutants, m => Assert.True(m is { Static: true, CoveredByReads: true }));
        Assert.All(result.Mutants.Where(m => !m.Static), m => Assert.False(m.CoveredByReads));
        using MutatedAssembly assembly = TestCompiler.Load(result);

        Assert.Subset(Reached("Nested"), mutants.Select(m => m.Id).ToHashSet());
        Assert.Empty(Reached("Other").Intersect(mutants.Select(m => m.Id)));
        Assert.Subset(Reached("Limit"), mutants.Select(m => m.Id).ToHashSet());
        Assert.Subset(Reached("Qualified", 1), mutants.Select(m => m.Id).ToHashSet());

        Assert.All(result.Mutants.Where(m => m.OriginalText == "3 + 4"), m => Assert.True(m.CoveredByReads));

        // The initializer runs with the mutant that is active then.
        using MutatedAssembly fresh = TestCompiler.Load(result);
        Mutant minus = mutants.Single(m => m.ReplacementText == "1 - 2");
        Assert.Equal(2, fresh.Call(minus.Id, "C", "Limit"));

        HashSet<int> Reached(string method, params object?[] arguments)
        {
            assembly.StartCoverage();
            assembly.Call(0, "C", method, arguments);
            return [.. assembly.StopCoverage()];
        }
    }

    [Theory]
    [InlineData("public static readonly int s_f = 1 + 2;", "")] // read from elsewhere
    [InlineData("internal static readonly int s_f = 1 + 2;", "")]
    [InlineData("private static int s_f = 1 + 2;", "")] // written later
    [InlineData("private static readonly int s_f = 1 + 2; static C() { }", "")] // its failure shows in every use of the type
    [InlineData("private static readonly int s_f = Count(1 + 2); private static int s_n; private static int Count(int n) => s_n += n;", "")] // does more
    [InlineData("private static readonly int s_f = 1 + 2; public static readonly int Twice = s_f * 2;", "")] // read by an initializer
    [InlineData("private static int s_n; private static readonly int s_f = s_n++ + (1 + 2);", "")] // changes something else
    [InlineData("private static readonly int s_f = 1 + 2;", "ref readonly int r = ref s_f;")] // read through a reference
    [InlineData("private static readonly int s_f = 1 + 2;", "System.Linq.Expressions.Expression<System.Func<int>> e = () => s_f;")]
    public void Every_test_runs_when_the_readers_of_a_field_are_not_all_known(string members, string statement)
    {
        CSharpMutationResult result = TestCompiler.Mutate($$"""
            public static class C
            {
                {{members}}

                public static int M() { {{statement}} return s_f; }
            }
            """);

        Assert.Contains(result.Mutants, m => m.OriginalText == "1 + 2");
        Assert.All(result.Mutants, m => Assert.False(m.CoveredByReads));
        TestCompiler.Load(result).Dispose();
    }

    [Fact]
    public void A_read_that_does_not_compile_when_it_is_recorded_is_left_as_it_was()
    {
        CSharpMutationResult result = TestCompiler.Mutate("""
            public static class C
            {
                private static readonly (int A, int B) s_pair = (1 + 2, 3);
                private static readonly int s_other = 4 + 5;

                // A part of a field has an address, a part of a call's result has none.
                public static int First(int a) { ref readonly int first = ref s_pair.A; return first * a; }

                public static int Second() => s_pair.B;

                public static int Other() => s_other;
            }
            """);

        Assert.Empty(result.UnresolvedErrors);
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.CompileError);
        Assert.Contains(result.Mutants, m => m.OriginalText == "1 + 2");
        Assert.All(result.Mutants.Where(m => m.OriginalText == "1 + 2"), m => Assert.True(m is { Static: true, CoveredByReads: false }));
        // The other field keeps its record.
        Mutant[] others = [.. result.Mutants.Where(m => m.OriginalText == "4 + 5")];
        Assert.NotEmpty(others);
        Assert.All(others, m => Assert.True(m.CoveredByReads));
        using MutatedAssembly assembly = TestCompiler.Load(result);
        assembly.StartCoverage();
        Assert.Equal((6, 3, 9), (assembly.Call(0, "C", "First", 2), assembly.Call(0, "C", "Second"), assembly.Call(0, "C", "Other")));
        Assert.Subset(assembly.StopCoverage().ToHashSet(), others.Select(m => m.Id).ToHashSet());
    }
}

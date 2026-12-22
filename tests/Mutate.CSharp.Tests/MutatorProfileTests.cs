using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>The opt-in mutators of the strong and all profiles: each one's mutants, that they compile, and how they are turned on.</summary>
public sealed class MutatorProfileTests
{
    private static readonly MutationFilter s_all = new() { Profile = MutatorProfile.All };

    // Every construct the opt-in mutators look at, in one compilation.
    private const string KitchenSink = """
        using System;
        using System.Collections.Generic;
        using System.Globalization;
        public sealed record Point(int X, int Y);
        public static class C
        {
            public static bool Less(int a, int b) => a < b;
            public static int Five() => 5;
            public static string Name(int n) => n switch { 1 => "one", 2 => "two", _ => "many" };
            public static Point MoveX(Point p) => p with { X = 10 };
            public static DateTime Later(DateTime d) => d.AddDays(2);
            public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);
            public static string Format(double x) => x.ToString("F1", CultureInfo.InvariantCulture);
            public static int Pad(int a, int b = 2) => a + b;
            public static int UsePad() => Pad(1, 5);
            public static string Upper(string s) { return s.ToUpperInvariant(); }
            public static void Check(int x) { if (x < 0) throw new ArgumentOutOfRangeException(nameof(x), "negative"); }
        }
        """;

    private static CSharpMutationResult Mutate(string source, MutationFilter? filter = null)
    {
        CSharpMutationResult result = TestCompiler.Mutate(source, filter ?? s_all);
        Assert.Empty(result.UnresolvedErrors);
        Assert.DoesNotContain(result.Mutants, m => m.Status == MutantStatus.CompileError);
        return result;
    }

    private static string[] Ids(CSharpMutationResult result, string prefix) =>
        [.. result.Mutants.Select(m => m.MutatorId).Where(id => id.StartsWith(prefix, StringComparison.Ordinal))];

    private static Mutant Single(CSharpMutationResult result, string id) => Assert.Single(result.Mutants, m => m.MutatorId == id);

    private static readonly string[] s_optInGroups =
        ["constant.", "switch.", "with.", "time.", "comparison.", "culture.", "argument.", "return.", "exception."];

    private static bool IsOptIn(string id) =>
        s_optInGroups.Any(g => id.StartsWith(g, StringComparison.Ordinal))
        || MutationEngine.Mutators.Single(d => d.Id == id).Profile != MutatorProfile.Default;

    [Fact]
    public void The_default_profile_runs_no_opt_in_mutator()
    {
        CSharpMutationResult result = Mutate(KitchenSink, MutationFilter.All);
        Assert.DoesNotContain(result.Mutants, m => IsOptIn(m.MutatorId));
        Assert.Contains(result.Mutants, m => m.MutatorId == "rel.lt-to-le");
    }

    [Fact]
    public void The_strong_profile_adds_every_opt_in_group_but_the_noisiest_constants()
    {
        CSharpMutationResult result = Mutate(KitchenSink, new MutationFilter { Profile = MutatorProfile.Strong });
        string[] ids = [.. result.Mutants.Select(m => m.MutatorId).Distinct()];
        foreach (string expected in (string[])["rel.lt-to-gt", "constant.to-zero", "switch.remove-arm", "with.remove", "time.add-negate",
            "comparison.ignore-case", "culture.invariant-to-current", "culture.remove-provider", "argument.remove-optional",
            "return.empty-string", "exception.to-base"])
        {
            Assert.Contains(expected, ids);
        }

        Assert.DoesNotContain("constant.increment", ids);
        Assert.DoesNotContain("constant.negate", ids);
        using MutatedAssembly assembly = TestCompiler.Load(result);
    }

    [Fact]
    public void The_all_profile_adds_the_noisiest_constants()
    {
        CSharpMutationResult result = Mutate(KitchenSink);
        Assert.Contains(result.Mutants, m => m.MutatorId == "constant.increment");
        Assert.Contains(result.Mutants, m => m.MutatorId == "constant.negate");
        using MutatedAssembly assembly = TestCompiler.Load(result);
    }

    [Fact]
    public void Include_patterns_turn_on_single_opt_in_mutators_and_exclusions_still_win()
    {
        CSharpMutationResult result = Mutate(KitchenSink, new MutationFilter { IncludeMutators = ["return.*", "with.remove"], ExcludeMutators = ["return.empty-string"] });
        string[] optIn = [.. result.Mutants.Select(m => m.MutatorId).Where(IsOptIn).Distinct().Order(StringComparer.Ordinal)];
        Assert.Equal(["return.default", "with.remove"], optIn);
    }

    [Fact]
    public void Every_opt_in_descriptor_names_a_profile_above_default_and_ids_are_unique()
    {
        Assert.Equal(MutationEngine.Mutators.Count, MutationEngine.Mutators.Select(d => d.Id).Distinct().Count());
        Assert.All(MutationEngine.Mutators.Where(d => s_optInGroups.Any(g => d.Id.StartsWith(g, StringComparison.Ordinal))),
            d => Assert.NotEqual(MutatorProfile.Default, d.Profile));
    }

    [Theory]
    [InlineData("default", MutatorProfile.Default)]
    [InlineData("Strong", MutatorProfile.Strong)]
    [InlineData("ALL", MutatorProfile.All)]
    public void Profile_names_parse(string text, MutatorProfile expected) => Assert.Equal(expected, MutatorProfiles.Parse(text));

    [Fact]
    public void Unknown_profile_names_do_not_parse() => Assert.Null(MutatorProfiles.Parse("extreme"));

    [Fact]
    public void Relational_operators_get_the_full_matrix()
    {
        CSharpMutationResult result = Mutate("""
            public static class C
            {
                public static bool Lt(int a, int b) => a < b;
                public static bool Eq(int a, int b) => a == b;
                public static bool Str(string a, string b) => a == b;
                public static bool Null(string? a) => a != null;
            }
            """);
        Assert.Equal(
            ["rel.lt-to-le", "rel.lt-to-ge", "rel.lt-to-gt", "rel.lt-to-eq", "rel.lt-to-ne", "eq.eq-to-ne", "eq.eq-to-lt", "eq.eq-to-le", "eq.eq-to-gt",
                "eq.eq-to-ge", "eq.eq-to-ne", "eq.ne-to-eq"],
            result.Mutants.Select(m => m.MutatorId).Where(id => id.StartsWith("rel.", StringComparison.Ordinal) || id.StartsWith("eq.", StringComparison.Ordinal)));

        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(true, assembly.Call(Single(result, "rel.lt-to-gt").Id, "C", "Lt", 2, 1));
        Assert.Equal(true, assembly.Call(Single(result, "eq.eq-to-lt").Id, "C", "Eq", 1, 2));
    }

    [Fact]
    public void Numeric_constants_are_replaced_keeping_their_type()
    {
        CSharpMutationResult result = Mutate("""
            public static class C
            {
                public static int Zero() => 0;
                public static long Big() => 7L;
                public static double Half() => 0.5;
                public static uint Unsigned() => 3u;
                public static int Max() => 2147483647;
                public static byte Small() { byte b = 5; return b; }
            }
            """);

        Assert.Equal(["constant.zero-to-one"], Ids(Mutate("public static class C { public static int Zero() => 0; }"), "constant."));
        Assert.Equal(["constant.to-zero", "constant.increment"], Ids(Mutate("public static class C { public static uint U() => 3u; }"), "constant."));
        Assert.DoesNotContain(result.Mutants, m => m.OriginalText == "2147483647" && m.MutatorId == "constant.increment");
        Assert.DoesNotContain(result.Mutants, m => m.OriginalText == "5" && m.MutatorId.StartsWith("constant.", StringComparison.Ordinal));

        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(1, assembly.Call(Single(result, "constant.zero-to-one").Id, "C", "Zero"));
        Assert.Equal(8L, assembly.Call(result.Mutants.Single(m => m.OriginalText == "7L" && m.MutatorId == "constant.increment").Id, "C", "Big"));
        Assert.Equal(-7L, assembly.Call(result.Mutants.Single(m => m.OriginalText == "7L" && m.MutatorId == "constant.negate").Id, "C", "Big"));
        Assert.Equal(1.5, assembly.Call(result.Mutants.Single(m => m.OriginalText == "0.5" && m.MutatorId == "constant.increment").Id, "C", "Half"));
        Assert.Equal(0.0, assembly.Call(result.Mutants.Single(m => m.OriginalText == "0.5" && m.MutatorId == "constant.to-zero").Id, "C", "Half"));
    }

    [Fact]
    public void Switch_arms_and_sections_are_removed_but_not_the_default()
    {
        CSharpMutationResult result = Mutate("""
            public static class C
            {
                public static string Name(int n) => n switch { 1 => "one", 2 => "two", _ => "many" };
                public static int Code(string s)
                {
                    switch (s)
                    {
                        case "a": return 1;
                        case "b": return 2;
                        default: return 0;
                    }
                }
            }
            """);
        Assert.Equal(2, result.Mutants.Count(m => m.MutatorId == "switch.remove-arm"));
        Assert.Equal(2, result.Mutants.Count(m => m.MutatorId == "switch.remove-section"));

        using MutatedAssembly assembly = TestCompiler.Load(result);
        int firstArm = result.Mutants.First(m => m.MutatorId == "switch.remove-arm").Id;
        Assert.Equal("many", assembly.Call(firstArm, "C", "Name", 1));
        Assert.Equal("two", assembly.Call(firstArm, "C", "Name", 2));
        int firstSection = result.Mutants.First(m => m.MutatorId == "switch.remove-section").Id;
        Assert.Equal(0, assembly.Call(firstSection, "C", "Code", "a"));
    }

    [Fact]
    public void Switch_sections_that_share_locals_or_jump_are_left_alone() =>
        // (Not through Mutate: the default statement.remove-expression cannot see that case 2 reads case 1's x.)
        Assert.Empty(Ids(TestCompiler.Mutate("""
            public static class C
            {
                public static int M(int n)
                {
                    switch (n)
                    {
                        case 1: int x = 1; return x;
                        case 2: x = 2; return x;
                        case 3: goto case 1;
                    }

                    return 0;
                }
            }
            """, s_all), "switch."));

    [Fact]
    public void With_expressions_are_removed()
    {
        CSharpMutationResult result = Mutate("""
            public sealed record P(int X);
            public static class C { public static int M(P p) => (p with { X = 10 }).X; }
            """);
        Mutant mutant = Single(result, "with.remove");
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Type p = assembly.Assembly.GetType("P", throwOnError: true)!;
        object point = Activator.CreateInstance(p, 1)!;
        Assert.Equal(10, assembly.Call(0, "C", "M", point));
        Assert.Equal(1, assembly.Call(mutant.Id, "C", "M", point));
    }

    [Fact]
    public void Date_and_time_arithmetic_changes_direction()
    {
        CSharpMutationResult result = Mutate("""
            using System;
            public static class C
            {
                public static DateTime Later(DateTime d) => d.AddDays(2);
                public static DateTime Earlier(DateTime d) => d.AddHours(-3);
                public static DateTimeOffset Plus(DateTimeOffset d, TimeSpan t) => d.Add(t);
                public static TimeSpan Minus(TimeSpan a, TimeSpan b) => a.Subtract(b);
                public static TimeSpan Since(DateTime a, DateTime b) => a.Subtract(b);
            }
            """);
        Assert.Equal(["time.add-negate", "time.add-negate", "time.add-to-subtract", "time.subtract-to-add"], Ids(result, "time."));

        using MutatedAssembly assembly = TestCompiler.Load(result);
        var day = new DateTime(2026, 1, 10, 12, 0, 0, DateTimeKind.Utc);
        Mutant[] negations = [.. result.Mutants.Where(m => m.MutatorId == "time.add-negate")];
        Assert.Equal(day.AddDays(-2), assembly.Call(negations[0].Id, "C", "Later", day));
        Assert.Equal(day.AddHours(3), assembly.Call(negations[1].Id, "C", "Earlier", day));
        Assert.Equal(TimeSpan.FromHours(3), assembly.Call(Single(result, "time.subtract-to-add").Id, "C", "Minus", TimeSpan.FromHours(1), TimeSpan.FromHours(2)));
    }

    [Fact]
    public void String_comparisons_swap_case_and_culture()
    {
        CSharpMutationResult result = Mutate("""
            using System;
            using System.Collections.Generic;
            public static class C
            {
                public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);
                public static bool Prefix(string a, string b) => a.StartsWith(b, StringComparison.InvariantCultureIgnoreCase);
                public static HashSet<string> Set() => new(StringComparer.OrdinalIgnoreCase);
            }
            """);
        Assert.Equal(["comparison.ignore-case", "comparison.match-case", "comparison.culture-swap", "comparison.match-case"], Ids(result, "comparison."));

        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(false, assembly.Call(0, "C", "Same", "a", "A"));
        Assert.Equal(true, assembly.Call(result.Mutants.First(m => m.MutatorId == "comparison.ignore-case").Id, "C", "Same", "a", "A"));
    }

    [Fact]
    public void Cultures_swap_and_format_providers_are_dropped()
    {
        CSharpMutationResult result = Mutate("""
            using System;
            using System.Globalization;
            public static class C
            {
                public static string Format(double x) => x.ToString("F1", CultureInfo.InvariantCulture);
                public static int Parse(string s) => int.Parse(s, NumberFormatInfo.CurrentInfo);
                public static string Create(int x) => string.Create(CultureInfo.InvariantCulture, $"{x}");
            }
            """);
        Assert.Equal(2, result.Mutants.Count(m => m.MutatorId == "culture.remove-provider")); // string.Create needs its provider
        Assert.Contains(result.Mutants, m => m.MutatorId == "culture.invariant-to-current" && m.ReplacementText == "CultureInfo.CurrentCulture");
        Assert.Contains(result.Mutants, m => m.MutatorId == "culture.current-to-invariant" && m.ReplacementText == "NumberFormatInfo.InvariantInfo");
        Assert.Contains(result.Mutants, m => m.MutatorId == "culture.remove-provider" && m.ReplacementText == "x.ToString(\"F1\")");

        // The test host may run in globalization-invariant mode, where every culture formats alike: run the mutants only.
        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal("1.5", assembly.Call(result.Mutants.First(m => m.MutatorId == "culture.remove-provider").Id, "C", "Format", 1.5));
        Assert.Equal(12, assembly.Call(result.Mutants.First(m => m.MutatorId == "culture.current-to-invariant").Id, "C", "Parse", "12"));
    }

    [Fact]
    public void Optional_arguments_are_dropped_when_the_same_method_still_binds()
    {
        CSharpMutationResult result = Mutate("""
            public static class C
            {
                public static int Add(int a, int b = 1, int c = 10) => a + b + c;
                public static int Last() => Add(1, 2, 3);
                public static int Named() => Add(1, c: 5);
                public static int AlreadyDefault() => Add(1, 1);
                public static int Overloaded() => Over(1, 2);
                public static int Over(int a) => a;
                public static int Over(int a, int b = 0) => a * b;
            }
            """);
        Mutant[] mutants = [.. result.Mutants.Where(m => m.MutatorId == "argument.remove-optional")];
        Assert.Equal(["Add(1, 2)", "Add(1)"], mutants.Select(m => m.ReplacementText));

        using MutatedAssembly assembly = TestCompiler.Load(result);
        Assert.Equal(13, assembly.Call(mutants[0].Id, "C", "Last"));
        Assert.Equal(12, assembly.Call(mutants[1].Id, "C", "Named"));
    }

    [Fact]
    public async Task Return_values_become_the_plainest_value_of_their_type()
    {
        CSharpMutationResult result = Mutate("""
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading.Tasks;
            public static class C
            {
                public static int Sum(int a, int b) { return a + b; }
                public static string Name(string s) => s.Trim();
                public static int[] Array(int n) => new[] { n };
                public static IEnumerable<int> Seq(int n) => Enumerable.Repeat(n, 2);
                public static List<int> List(int n) => new() { n };
                public static string? Maybe(string s) => s.Length > 0 ? s : null;
                public static T Same<T>(T t) => t;
                public static async Task<int> Later(int n) { await Task.CompletedTask; return n * 2; }
                public static void Set(int v) => _ = v + 1;
                public static int Literal() => 42;
            }
            """);
        Assert.Equal(
            ["return.default", "return.empty-string", "return.empty-collection", "return.empty-collection", "return.empty-collection",
                "return.empty-string", "return.default", "return.default"],
            Ids(result, "return."));

        using MutatedAssembly assembly = TestCompiler.Load(result);
        Mutant[] mutants = [.. result.Mutants.Where(m => m.MutatorId.StartsWith("return.", StringComparison.Ordinal))];
        Assert.Equal(0, assembly.Call(mutants[0].Id, "C", "Sum", 2, 3));
        Assert.Equal("", assembly.Call(mutants[1].Id, "C", "Name", " x "));
        Assert.Empty((int[])assembly.Call(mutants[2].Id, "C", "Array", 1)!);
        Assert.Empty((IEnumerable<int>)assembly.Call(mutants[3].Id, "C", "Seq", 1)!);
        Assert.Empty((List<int>)assembly.Call(mutants[4].Id, "C", "List", 1)!);
        Assert.Equal("", assembly.Call(mutants[5].Id, "C", "Maybe", "x"));
        Assert.Equal(0, await (Task<int>)assembly.Call(mutants[7].Id, "C", "Later", 4)!);
    }

    [Fact]
    public void Specific_exceptions_become_plain_exceptions()
    {
        CSharpMutationResult result = Mutate("""
            using System;
            public static class C
            {
                public static void Check(int x) { if (x < 0) throw new ArgumentOutOfRangeException("x is negative"); }
                public static string Get(string? s) => s ?? throw new ArgumentNullException(nameof(s));
                public static void Plain() => throw new Exception("plain");
            }
            """);
        Mutant[] mutants = [.. result.Mutants.Where(m => m.MutatorId == "exception.to-base")];
        Assert.Equal(["new global::System.Exception(\"x is negative\")", "new global::System.Exception(nameof(s))"], mutants.Select(m => m.ReplacementText));

        using MutatedAssembly assembly = TestCompiler.Load(result);
        var thrown = Assert.Throws<System.Reflection.TargetInvocationException>(() => assembly.Call(mutants[0].Id, "C", "Check", -1));
        Assert.Equal(typeof(Exception), thrown.InnerException!.GetType());
        Assert.Equal("x is negative", thrown.InnerException.Message);
    }

    [Fact]
    public void A_larger_program_compiles_with_every_opt_in_mutant()
    {
        // Generics, async, iterators, records, LINQ, pattern matching and nullable code with every profile mutant placed.
        CSharpMutationResult result = Mutate("""
            using System;
            using System.Collections.Generic;
            using System.Globalization;
            using System.Linq;
            using System.Threading.Tasks;
            public sealed record Item(string Name, decimal Price, int Count = 1);
            public sealed class Cart
            {
                private readonly List<Item> _items = [];
                public int Count => _items.Count;
                public decimal Total => _items.Sum(i => i.Price * i.Count);
                public Cart Add(Item item, int times = 1)
                {
                    if (times <= 0) throw new ArgumentOutOfRangeException(nameof(times), "times must be positive");
                    for (int i = 0; i < times; i++) _items.Add(item with { Count = item.Count });
                    return this;
                }
                public IEnumerable<string> Names() { foreach (var i in _items) yield return i.Name.ToUpper(CultureInfo.InvariantCulture); }
                public string Describe() => Count switch { 0 => "empty", 1 => "one item", _ => $"{Count} items" };
                public bool Has(string name) => _items.Any(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
                public async Task<decimal> TotalAsync() { await Task.Yield(); return Total; }
                public Item? Find(string name) => _items.FirstOrDefault(i => i.Name == name);
                public DateTime Due(DateTime from) => from.AddDays(Count > 3 ? 7 : 14).AddHours(1.5);
                public string Price(decimal p) => p.ToString("C2", CultureInfo.CurrentCulture);
                public static T Max<T>(T a, T b) where T : IComparable<T> => a.CompareTo(b) >= 0 ? a : b;
                public (int, string) Pair() => (Count, Describe());
                public KeyValuePair<string, int> Entry() => new("k", Count);
            }
            """);
        Assert.True(result.Mutants.Count(m => IsOptIn(m.MutatorId)) > 30);
        using MutatedAssembly assembly = TestCompiler.Load(result);
    }
}

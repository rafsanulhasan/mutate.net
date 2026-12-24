using Microsoft.CodeAnalysis.CSharp;

namespace MutateNet.CSharp.Tests;

/// <summary>Every mutant of a C# 7.3 source, the language of .NET Framework projects: none may need a newer language version.</summary>
public sealed class OldLanguageMutantListTests
{
    [Fact]
    public void Members_of_a_generic_class() => MutantList.Check(
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        namespace N
        {
            public class C<T> where T : class
            {
                private readonly List<int> _items = new List<int> { 1, 2 };
                private int[] _array = new[] { 1, 2 };
                private Dictionary<string, int> _map = new Dictionary<string, int>();
                public int Number(int a) { a++; return a; }
                public T Generic(T a) { Number(1); return a; }
                public Dictionary<string, List<T>> Types() { Number(1); return null; }
                public int? Nullable(int? a) { Number(1); return a ?? 5; }
                public async Task<int> Async() { await Task.Delay(1); return 1; }
                public Func<int, int> Local() { int f(int x) { Number(x); return x + 1; } return f; }
                public bool Null(object o) => o is null || o is string s && s.Length > 0;
                public bool NotNull(string s) => !(s is null) && s != null;
                public string Text(string s) { switch (s) { case "a": return "b"; case null: return s; default: return string.IsNullOrEmpty(s) ? "" : s.Trim(); } }
                public string Interpolated(int a) => $"{a}";
                public FormattableString Formattable(int a) => $"{a}";
                public int Assign(int a) { a += 2; a = a - 1; string s = null; s = s ?? "x"; return a + s.Length; }
                public IEnumerable<int> Iterate() { yield return 1; yield return 2; }
                public int Property { get { return _items.Count; } set { if (value > 1) { _items.Add(value); } } }
                public bool Linq() => _items.Any(x => x > 1) && _items.OrderBy(x => x).First() == 1;
                public (int, string) Tuple() { Number(1); return (1, "a"); }
                public void Throw(object o) { if (o == null) { throw new ArgumentNullException(nameof(o)); } }
                public object Boxed(int a) { Number(1); return a; }
                public dynamic Dynamic() { Number(1); return 1; }
            }
        }
        """,
        [],
        ["return.*"],
        """
        initializer.collection-to-empty: new List<int> { 1, 2 } => new List<int> { }
        block.remove: { a++; return a; } => { return default(int); }
        statement.remove-expression: a++; => { }
        unary.postinc-to-postdec: a++ => a--
        return.default: a => default(int)
        block.remove: { Number(1); return a; } => { return default(T); }
        statement.remove-expression: Number(1); => { }
        return.default: a => default(T)
        block.remove: { Number(1); return null; } => { return default(global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.List<T>>); }
        statement.remove-expression: Number(1); => { }
        block.remove: { Number(1); return a ?? 5; } => { return default(int? ); }
        statement.remove-expression: Number(1); => { }
        return.default: a ?? 5 => default(int)
        null.coalesce-right: a ?? 5 => 5
        block.remove: { await Task.Delay(1); return 1; } => { return default(int); }
        statement.remove-expression: await Task.Delay(1); => { }
        block.remove: { int f(int x) { Number(x); return x + 1; } return f; } => { return default(global::System.Func<int, int>); }
        block.remove: { Number(x); return x + 1; } => { return default(int); }
        statement.remove-expression: Number(x); => { }
        return.default: x + 1 => default(int)
        arith.plus-to-minus: x + 1 => x - 1
        pattern.negate: o is null => !(o is null)
        rel.gt-to-ge: s.Length > 0 => s.Length >= 0
        rel.gt-to-le: s.Length > 0 => s.Length <= 0
        return.default: !(s is null) && s != null => default(bool)
        logic.and-to-or: !(s is null) && s != null => !(s is null) || s != null
        logic.remove-not: !(s is null) => (s is null)
        pattern.negate: s is null => !(s is null)
        eq.ne-to-eq: s != null => s == null
        block.remove: { switch (s) { case "a": return "b"; case null: return s; default: return string.IsNullOrEmpty(s) ? "" : s.Trim(); } } => { return default(string); }
        string.to-empty: "b" => ""
        return.empty-string: s => ""
        return.empty-string: string.IsNullOrEmpty(s) ? "" : s.Trim() => ""
        conditional.to-true: string.IsNullOrEmpty(s) => true
        conditional.to-false: string.IsNullOrEmpty(s) => false
        conditional.negate: string.IsNullOrEmpty(s) => !(string.IsNullOrEmpty(s))
        string.isnullor-to-null-check: string.IsNullOrEmpty(s) => (s is null)
        string.isnullorempty-to-empty-check: string.IsNullOrEmpty(s) => (s == "")
        string.empty-to-filled: "" => "mutate.net"
        string.trim-to-empty: s.Trim() => ""
        return.empty-string: $"{a}" => ""
        string.interpolated-to-empty: $"{a}" => ""
        string.interpolated-to-empty: $"{a}" => (global::System.FormattableString)$""
        block.remove: { a += 2; a = a - 1; string s = null; s = s ?? "x"; return a + s.Length; } => { return default(int); }
        statement.remove-expression: a += 2; => { }
        assign.add-to-sub: a += 2 => a -= 2
        statement.remove-expression: a = a - 1; => { }
        arith.minus-to-plus: a - 1 => a + 1
        statement.remove-expression: s = s ?? "x"; => { }
        null.coalesce-left: s ?? "x" => s
        null.coalesce-right: s ?? "x" => "x"
        null.coalesce-swap: s ?? "x" => "x" ?? s
        string.to-empty: "x" => ""
        return.default: a + s.Length => default(int)
        arith.plus-to-minus: a + s.Length => a - s.Length
        block.remove: { yield return 1; yield return 2; } => { yield break; }
        statement.remove-yield-return: yield return 1; => { }
        statement.remove-yield-return: yield return 2; => { }
        block.remove: { return _items.Count; } => { return default(int); }
        return.default: _items.Count => default(int)
        block.remove: { if (value > 1) { _items.Add(value); } } => { }
        conditional.to-true: value > 1 => true
        conditional.to-false: value > 1 => false
        conditional.negate: value > 1 => !(value > 1)
        rel.gt-to-ge: value > 1 => value >= 1
        rel.gt-to-le: value > 1 => value <= 1
        statement.remove-void-call: _items.Add(value); => { }
        return.default: _items.Any(x => x > 1) && _items.OrderBy(x => x).First() == 1 => default(bool)
        logic.and-to-or: _items.Any(x => x > 1) && _items.OrderBy(x => x).First() == 1 => _items.Any(x => x > 1) || _items.OrderBy(x => x).First() == 1
        linq.any-to-all: _items.Any(x => x > 1) => _items.All(x => x > 1)
        rel.gt-to-ge: x > 1 => x >= 1
        rel.gt-to-le: x > 1 => x <= 1
        eq.eq-to-ne: _items.OrderBy(x => x).First() == 1 => _items.OrderBy(x => x).First() != 1
        linq.first-to-last: _items.OrderBy(x => x).First() => _items.OrderBy(x => x).Last()
        linq.first-to-firstordefault: _items.OrderBy(x => x).First() => _items.OrderBy(x => x).FirstOrDefault()
        linq.orderby-to-orderbydescending: _items.OrderBy(x => x) => _items.OrderByDescending(x => x)
        block.remove: { Number(1); return (1, "a"); } => { return default((int, string)); }
        statement.remove-expression: Number(1); => { }
        return.default: (1, "a") => default((int, string))
        string.to-empty: "a" => ""
        block.remove: { if (o == null) { throw new ArgumentNullException(nameof(o)); } } => { }
        conditional.to-true: o == null => true
        conditional.to-false: o == null => false
        conditional.negate: o == null => !(o == null)
        eq.eq-to-ne: o == null => o != null
        statement.remove-throw: throw new ArgumentNullException(nameof(o)); => { }
        block.remove: { Number(1); return a; } => { return default(object); }
        statement.remove-expression: Number(1); => { }
        return.default: a => default(int)
        block.remove: { Number(1); return 1; } => { return default(dynamic); }
        statement.remove-expression: Number(1); => { }
        """,
        LanguageVersion.CSharp7_3);

    [Fact]
    public void A_pattern_is_negated_with_not_since_csharp_9() =>
        Assert.Contains(
            TestCompiler.Mutate(TestCompiler.Compile("public static class C { public static bool M(object o) => o is string; public static bool N(int i) => i is 1; }", language: LanguageVersion.CSharp9), new CSharpMutationOptions()).Mutants,
            m => m.ReplacementText == "i is not 1");

    [Fact]
    public void A_default_value_needs_no_type_since_csharp_8() =>
        Assert.Contains(
            "return default!;",
            Assert.Single(TestCompiler.Mutate(TestCompiler.Compile("public static class C { public static object M(object o) { return o; } }", language: LanguageVersion.CSharp8), new CSharpMutationOptions()).Mutants).ReplacementText,
            StringComparison.Ordinal);
}

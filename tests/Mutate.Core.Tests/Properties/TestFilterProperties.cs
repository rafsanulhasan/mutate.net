using System.Text;
using CsCheck;

namespace MutateNet.Core.Tests.Properties;

/// <summary>Any filter, written out and parsed, selects what a direct evaluation of it selects.</summary>
public sealed class TestFilterProperties
{
    private abstract record Expression;

    private sealed record Condition(string Property, string Operator, string Value) : Expression;

    private sealed record And(Expression Left, Expression Right) : Expression;

    private sealed record Or(Expression Left, Expression Right) : Expression;

    private sealed record Not(Expression Inner) : Expression;

    // Few letters, so conditions often match; the operators stand for themselves once escaped.
    private static readonly Gen<string> s_value = Gen.Char["aAb*?|&()=~!\\,"].Array[1, 4].Select(c => new string(c));

    private static readonly Gen<string> s_text = Gen.Char["aAbB.|(=!\\"].Array[0, 5].Select(c => new string(c));

    private static readonly Gen<Expression> s_condition = Gen.Select(
        Gen.OneOf("FullyQualifiedName", "name", "DisplayName", "ClassName", "Category", "TestCategory", "Owner"),
        Gen.OneOf("=", "!=", "~", "!~"),
        s_value,
        (property, op, value) => (Expression)new Condition(property, op, value));

    private static readonly Gen<Expression> s_expression = Gen.Recursive<Expression>((depth, inner) => depth > 3
        ? s_condition
        : Gen.Frequency(
            (3, s_condition),
            (2, Gen.Select(inner, inner, (a, b) => (Expression)new And(a, b))),
            (2, Gen.Select(inner, inner, (a, b) => (Expression)new Or(a, b))),
            (1, inner.Select(e => (Expression)new Not(e)))));

    private static readonly Gen<TestInfo> s_test = Gen.Select(
        s_text,
        s_text,
        Gen.Select(Gen.OneOf("Category", "testcategory", "Owner", "a"), s_text, KeyValuePair.Create).Array[0, 3],
        s_text.Null(),
        s_text.Null(),
        (name, display, traits, type, method) => new TestInfo(name, display, traits, type, method));

    /// <summary>The filter's text; <paramref name="space"/> goes wherever spaces are allowed.</summary>
    private static string Text(Expression expression, string space) => expression switch
    {
        Condition c => $"{space}{c.Property}{space}{c.Operator}{space}{Escape(c.Value)}{space}",
        And a => Factor(a.Left, space) + "&" + Factor(a.Right, space),
        Or o => Text(o.Left, space) + "|" + Text(o.Right, space),
        Not n => $"{space}!{space}({Text(n.Inner, space)}){space}",
        _ => throw new ArgumentOutOfRangeException(nameof(expression)),
    };

    /// <summary>One side of an "and", which binds before "or".</summary>
    private static string Factor(Expression side, string space) => side is Or ? $"{space}({Text(side, space)}){space}" : Text(side, space);

    private static string Escape(string value)
    {
        var text = new StringBuilder();
        foreach (char c in value)
        {
            text.Append(char.IsLetter(c) || c is '*' or '?' ? "" : "\\").Append(c);
        }

        return text.ToString();
    }

    private static bool Evaluate(Expression expression, TestInfo test) => expression switch
    {
        And a => Evaluate(a.Left, test) & Evaluate(a.Right, test),
        Or o => Evaluate(o.Left, test) | Evaluate(o.Right, test),
        Not n => !Evaluate(n.Inner, test),
        Condition { Operator: "=" } c => Values(c.Property, test).Any(v => Like(c.Value, v)),
        Condition { Operator: "!=" } c => !Values(c.Property, test).Any(v => Like(c.Value, v)),
        Condition { Operator: "~" } c => Values(c.Property, test).Any(v => v.Contains(c.Value, StringComparison.OrdinalIgnoreCase)),
        Condition c => !Values(c.Property, test).Any(v => v.Contains(c.Value, StringComparison.OrdinalIgnoreCase)),
        _ => throw new ArgumentOutOfRangeException(nameof(expression)),
    };

    private static IEnumerable<string> Values(string property, TestInfo test) => property switch
    {
        "FullyQualifiedName" => [test.FullyQualifiedName],
        "name" => new[] { test.DisplayName, test.MethodName }.OfType<string>(),
        "DisplayName" => [test.DisplayName],
        "ClassName" => new[] { test.ClassName }.OfType<string>(),
        "Owner" => test.Traits.Where(t => t.Key == "Owner").Select(t => t.Value),
        // A category is the value of a Category trait, or a trait's name when it has no value.
        _ => test.Traits.Where(t => t.Key is "Category" or "testcategory").Select(t => t.Value)
            .Concat(test.Traits.Where(t => t.Key is "Owner" or "a" && t.Value.Length == 0).Select(t => t.Key)),
    };

    private static bool Like(string pattern, string text) => pattern.Length == 0
        ? text.Length == 0
        : pattern[0] == '*'
            ? Enumerable.Range(0, text.Length + 1).Any(skipped => Like(pattern[1..], text[skipped..]))
            : text.Length > 0 && (pattern[0] == '?' || char.ToUpperInvariant(pattern[0]) == char.ToUpperInvariant(text[0])) && Like(pattern[1..], text[1..]);

    [Fact]
    public void A_filter_selects_what_its_expression_says() =>
        Gen.Select(s_expression, Gen.OneOf("", " "), s_test.Array[1, 5]).Sample(
            (expression, space, tests) =>
            {
                TestFilter filter = TestFilter.Parse(Text(expression, space));
                return tests.All(t => filter.Matches(t) == Evaluate(expression, t));
            },
            iter: 2000);

    [Fact]
    public void Any_text_parses_or_says_what_is_wrong_with_it() =>
        Gen.Char["aB =~!&|()\\*?,"].Array[0, 12].Select(c => new string(c)).Sample(
            text => TestFilter.TryParse(text, out TestFilter? filter, out string? error)
                ? filter!.Expression == text && error is null
                : filter is null && error!.Length > 0,
            iter: 5000);
}

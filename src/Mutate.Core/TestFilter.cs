using System.Text;
using System.Text.RegularExpressions;

namespace MutateNet.Core;

/// <summary>What a test filter can see of a test.</summary>
/// <param name="FullyQualifiedName">Namespace, class and method, such as <c>MyApp.Tests.OrderTests.Totals_add_up</c>.</param>
/// <param name="DisplayName">The name the framework shows.</param>
/// <param name="Traits">Traits and categories, as key and value. A category with no value has an empty value.</param>
/// <param name="ClassName">The fully qualified class, when known.</param>
/// <param name="MethodName">The method, when known.</param>
public sealed record TestInfo(
    string FullyQualifiedName,
    string DisplayName,
    IReadOnlyList<KeyValuePair<string, string>> Traits,
    string? ClassName = null,
    string? MethodName = null);

/// <summary>
/// Selects tests with the syntax of <c>dotnet test --filter</c> (VSTest's test case filter), evaluated by mutate.net
/// itself, so it means the same for every test framework. A condition is <c>Property=value</c> (equals),
/// <c>!=</c> (does not equal), <c>~</c> (contains) or <c>!~</c> (does not contain); conditions combine with
/// <c>&amp;</c> (and, binds first), <c>|</c> (or), parentheses and <c>!( )</c> (not). Properties:
/// <c>FullyQualifiedName</c>, <c>Name</c>, <c>DisplayName</c>, <c>ClassName</c>, <c>Category</c> or
/// <c>TestCategory</c>, and any trait name. A value of <c>=</c> may hold <c>*</c> and <c>?</c> wildcards. A term with
/// no operator matches the fully qualified name: as a wildcard pattern when it has <c>*</c> or <c>?</c>, else when
/// it contains the term (as <c>dotnet test --filter Orders</c> does). An expression with no operator at all may list
/// several such terms separated by commas. Comparisons ignore case. <c>\</c> escapes the next character.
/// </summary>
public sealed class TestFilter
{
    private readonly Node _root;

    private TestFilter(string expression, Node root)
    {
        Expression = expression;
        _root = root;
    }

    /// <summary>The expression as given.</summary>
    public string Expression { get; }

    /// <summary>Parses an expression. Throws <see cref="FormatException"/>, saying where, when it is not valid.</summary>
    public static TestFilter Parse(string expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new FormatException("The test filter is empty.");
        }

        if (!HasOperator(expression) && expression.Contains(',', StringComparison.Ordinal))
        {
            // A plain list of names or patterns: "MyApp.Tests.Orders.*, MyApp.Tests.Billing.*".
            Node? any = null;
            foreach (string term in expression.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                Node condition = Bare(Unescape(term));
                any = any is null ? condition : new Or(any, condition);
            }

            return any is null ? throw new FormatException("The test filter is empty.") : new TestFilter(expression, any);
        }

        var parser = new Parser(expression);
        Node root = parser.ParseOr();
        parser.SkipSpaces();
        if (!parser.AtEnd)
        {
            throw parser.Error(parser.Peek == ')' ? "a ')' with no '(' before it" : $"unexpected '{parser.Peek}'");
        }

        return new TestFilter(expression, root);
    }

    /// <summary>Like <see cref="Parse"/>, but returns the reason instead of throwing.</summary>
    public static bool TryParse(string expression, out TestFilter? filter, out string? error)
    {
        try
        {
            filter = Parse(expression);
            error = null;
            return true;
        }
        catch (FormatException ex)
        {
            filter = null;
            error = ex.Message;
            return false;
        }
    }

    /// <summary>True when the test is selected.</summary>
    public bool Matches(TestInfo test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return _root.Evaluate(test);
    }

    /// <inheritdoc />
    public override string ToString() => Expression;

    private static bool HasOperator(string expression)
    {
        for (int i = 0; i < expression.Length; i++)
        {
            char c = expression[i];
            if (c == '\\')
            {
                i++;
            }
            else if (c is '=' or '~' or '&' or '|' or '(' or ')')
            {
                return true;
            }
        }

        return false;
    }

    private static string Unescape(string text)
    {
        if (!text.Contains('\\', StringComparison.Ordinal))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
            }

            builder.Append(text[i]);
        }

        return builder.ToString();
    }

    private static Condition Bare(string term) =>
        term.AsSpan().IndexOfAny('*', '?') >= 0
            ? new Condition("FullyQualifiedName", Operator.Equals, term)
            : new Condition("FullyQualifiedName", Operator.Contains, term);

    /// <summary>The values a property has for a test; a test may have several (traits, categories) or none.</summary>
    internal static IEnumerable<string> Values(TestInfo test, string property)
    {
        switch (property.ToUpperInvariant())
        {
            case "FULLYQUALIFIEDNAME":
                yield return test.FullyQualifiedName;
                break;
            case "NAME":
                yield return test.DisplayName;
                if (test.MethodName is { } method)
                {
                    yield return method;
                }

                break;
            case "DISPLAYNAME":
                yield return test.DisplayName;
                break;
            case "CLASSNAME":
                if (test.ClassName is { } className)
                {
                    yield return className;
                }

                break;
            case "CATEGORY" or "TESTCATEGORY":
                foreach (KeyValuePair<string, string> trait in test.Traits)
                {
                    // xUnit: [Trait("Category", "Fast")]. MSTest and NUnit categories arrive as a key with no value.
                    if (trait.Key.Equals("Category", StringComparison.OrdinalIgnoreCase) || trait.Key.Equals("TestCategory", StringComparison.OrdinalIgnoreCase))
                    {
                        yield return trait.Value;
                    }
                    else if (trait.Value.Length == 0)
                    {
                        yield return trait.Key;
                    }
                }

                break;
            default:
                foreach (KeyValuePair<string, string> trait in test.Traits)
                {
                    if (trait.Key.Equals(property, StringComparison.OrdinalIgnoreCase))
                    {
                        yield return trait.Value;
                    }
                }

                break;
        }
    }

    private enum Operator
    {
        Equals,
        NotEquals,
        Contains,
        NotContains,
    }

    private abstract class Node
    {
        public abstract bool Evaluate(TestInfo test);
    }

    private sealed class And(Node left, Node right) : Node
    {
        public override bool Evaluate(TestInfo test) => left.Evaluate(test) && right.Evaluate(test);
    }

    private sealed class Or(Node left, Node right) : Node
    {
        public override bool Evaluate(TestInfo test) => left.Evaluate(test) || right.Evaluate(test);
    }

    private sealed class Not(Node inner) : Node
    {
        public override bool Evaluate(TestInfo test) => !inner.Evaluate(test);
    }

    private sealed class Condition : Node
    {
        private readonly string _property;
        private readonly Operator _operator;
        private readonly string _value;
        private readonly Regex? _pattern;

        public Condition(string property, Operator op, string value)
        {
            _property = property;
            _operator = op;
            _value = value;
            if (op is Operator.Equals or Operator.NotEquals && value.AsSpan().IndexOfAny('*', '?') >= 0)
            {
                string regex = "^" + Regex.Escape(value).Replace(@"\*", ".*", StringComparison.Ordinal).Replace(@"\?", ".", StringComparison.Ordinal) + "$";
                _pattern = new Regex(regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
            }
        }

        public override bool Evaluate(TestInfo test)
        {
            bool any = false;
            foreach (string value in Values(test, _property))
            {
                bool hit = _operator is Operator.Equals or Operator.NotEquals
                    ? _pattern?.IsMatch(value) ?? value.Equals(_value, StringComparison.OrdinalIgnoreCase)
                    : value.Contains(_value, StringComparison.OrdinalIgnoreCase);
                if (hit)
                {
                    any = true;
                    break;
                }
            }

            // As in VSTest, "!=" and "!~" hold when no value matches, a test without the property included.
            return _operator is Operator.Equals or Operator.Contains ? any : !any;
        }
    }

    private sealed class Parser(string text)
    {
        private int _position;

        public bool AtEnd => _position >= text.Length;

        public char Peek => text[_position];

        public FormatException Error(string problem) =>
            new($"Test filter '{text}': {problem} at position {_position + 1}.");

        public void SkipSpaces()
        {
            while (!AtEnd && char.IsWhiteSpace(Peek))
            {
                _position++;
            }
        }

        public Node ParseOr()
        {
            Node left = ParseAnd();
            SkipSpaces();
            while (!AtEnd && Peek == '|')
            {
                _position++;
                left = new Or(left, ParseAnd());
                SkipSpaces();
            }

            return left;
        }

        private Node ParseAnd()
        {
            Node left = ParseUnary();
            SkipSpaces();
            while (!AtEnd && Peek == '&')
            {
                _position++;
                left = new And(left, ParseUnary());
                SkipSpaces();
            }

            return left;
        }

        private Node ParseUnary()
        {
            SkipSpaces();
            if (AtEnd)
            {
                throw Error("a condition is missing");
            }

            if (Peek == '!' && NextNonSpace(_position + 1) == '(')
            {
                _position = text.IndexOf('(', _position);
                return new Not(ParseGroup());
            }

            return Peek == '(' ? ParseGroup() : ParseCondition();
        }

        private Node ParseGroup()
        {
            int open = _position;
            _position++;
            Node inner = ParseOr();
            SkipSpaces();
            if (AtEnd || Peek != ')')
            {
                _position = open;
                throw Error("the '(' is not closed");
            }

            _position++;
            return inner;
        }

        private char? NextNonSpace(int from)
        {
            for (int i = from; i < text.Length; i++)
            {
                if (!char.IsWhiteSpace(text[i]))
                {
                    return text[i];
                }
            }

            return null;
        }

        private Condition ParseCondition()
        {
            int start = _position;
            var raw = new StringBuilder();
            while (!AtEnd && Peek is not ('&' or '|' or '(' or ')'))
            {
                if (Peek == '\\' && _position + 1 < text.Length)
                {
                    raw.Append(Peek);
                    _position++;
                }

                raw.Append(Peek);
                _position++;
            }

            string condition = raw.ToString();
            if (!AtEnd && Peek == '(')
            {
                throw Error("a '(' inside a value (escape it as \\( )");
            }

            // The first operator not escaped: !=, !~, = or ~.
            for (int i = 0; i < condition.Length; i++)
            {
                char c = condition[i];
                if (c == '\\')
                {
                    i++;
                    continue;
                }

                Operator? op = c switch
                {
                    '!' when i + 1 < condition.Length && condition[i + 1] == '=' => Operator.NotEquals,
                    '!' when i + 1 < condition.Length && condition[i + 1] == '~' => Operator.NotContains,
                    '=' => Operator.Equals,
                    '~' => Operator.Contains,
                    _ => null,
                };
                if (op is null)
                {
                    continue;
                }

                string property = Unescape(condition[..i].Trim());
                string value = Unescape(condition[(i + (op is Operator.NotEquals or Operator.NotContains ? 2 : 1))..].Trim());
                if (property.Length == 0)
                {
                    _position = start;
                    throw Error("a property name is missing before the operator");
                }

                if (property.Any(char.IsWhiteSpace))
                {
                    _position = start;
                    throw Error($"'{property}' is not a property name");
                }

                return new Condition(property, op.Value, value);
            }

            string term = Unescape(condition.Trim());
            if (term.Length == 0)
            {
                throw Error("a condition is missing");
            }

            return Bare(term);
        }
    }
}

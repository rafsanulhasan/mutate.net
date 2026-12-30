using FSharp.Compiler.Syntax;
using MutateNet.Core;
using Range = FSharp.Compiler.Text.Range;

namespace MutateNet.FSharp;

/// <summary>The calls that <see cref="MutationFilter.IgnoreMethods"/> names, with their arguments, as in C#.</summary>
internal sealed partial class FSharpMutantFinder
{
    /// <summary>Notes <c>f a b</c>, <c>x |> f a</c> and <c>f a |> ignore</c> when a pattern names <c>f</c>.</summary>
    private void IgnoreCall(SynExpr.App app)
    {
        if (_ignoreMethods.Length == 0)
        {
            return;
        }

        SynExpr called = app;
        if (app.funcExpr is SynExpr.App { isInfix: true } inner && OperatorName(inner.funcExpr) == "op_PipeRight")
        {
            called = LastName(app.argExpr) == "ignore" ? inner.argExpr : app.argExpr;
        }

        SynExpr function = Applied(Unparenthesize(called)).Function;
        function = function is SynExpr.TypeApp generic ? generic.expr : function;
        if (LastIdent(function) is { } name)
        {
            string text = string.Concat(Text(function.Range).Where(c => !char.IsWhiteSpace(c)));
            Ignore(app.Range, text);
            if (_symbols.Function(name.idRange) is { Member.IsConstructor: true })
            {
                Ignore(app.Range, text + ".ctor"); // F# leaves out "new"
            }
        }
    }

    private void Ignore(Range range, string call)
    {
        if (Array.Find(_ignoreMethods, p => p.IsMatch(call)) is { } pattern)
        {
            (int start, int end) = Span(range);
            _ignoredCalls.Add((start, end, pattern.Pattern));
        }
    }

    /// <summary>The pattern that leaves out the code between two offsets: a part of one call, or a block of nothing but such calls.</summary>
    private string? IgnoredMethod(int start, int end)
    {
        if (_ignoredCalls.Count == 0)
        {
            return null;
        }

        if (_ignoredCalls.FirstOrDefault(c => c.Start <= start && end <= c.End) is { Pattern: { } pattern })
        {
            return pattern;
        }

        int at = start;
        foreach ((int from, int to, _) in _ignoredCalls.Where(c => start <= c.Start && c.End <= end).OrderBy(c => c.Start))
        {
            if (from > at && !string.IsNullOrWhiteSpace(_text[at..from]))
            {
                return null;
            }

            at = Math.Max(at, to);
        }

        return at > start && string.IsNullOrWhiteSpace(_text[at..end]) ? _ignoredCalls.First(c => start <= c.Start && c.End <= end).Pattern : null;
    }
}

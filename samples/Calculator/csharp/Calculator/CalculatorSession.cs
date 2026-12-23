namespace Calculator;

/// <summary>One line of the history.</summary>
public sealed record HistoryEntry(string Expression, double Result);

/// <summary>A calculator as its user sees it: expressions, variables, the last answer, a memory key and a history.</summary>
public sealed class CalculatorSession
{
    public const int HistoryLimit = 20;

    private readonly Dictionary<string, double> _variables = new() { ["pi"] = Math.PI, ["e"] = Math.E, ["ans"] = 0 };
    private readonly List<HistoryEntry> _history = [];

    public double Memory { get; private set; }

    public double Answer => _variables["ans"];

    public IReadOnlyList<HistoryEntry> History => _history;

    /// <summary>Works out "1 + 2", or "x = 1 + 2", which also keeps the result as x.</summary>
    public double Evaluate(string expression)
    {
        IReadOnlyList<Token> tokens = Tokenizer.Tokenize(expression);
        bool assigns = tokens.Count > 2 && tokens[0].Kind == TokenKind.Name && tokens[1].Text == "=";
        if (assigns && IsReserved(tokens[0].Text))
        {
            throw new CalculatorException($"'{tokens[0].Text}' cannot be changed");
        }

        double result = new Parser(assigns ? [.. tokens.Skip(2)] : tokens, _variables).Evaluate();
        if (assigns)
        {
            _variables[tokens[0].Text] = result;
        }

        _variables["ans"] = result;
        Remember(new HistoryEntry(expression.Trim(), result));
        return result;
    }

    public void MemoryAdd() => Memory += Answer;

    public void MemorySubtract() => Memory -= Answer;

    public void MemoryClear() => Memory = 0;

    /// <summary>Makes the memory the last answer.</summary>
    public double MemoryRecall()
    {
        _variables["ans"] = Memory;
        return Memory;
    }

    public void ClearHistory() => _history.Clear();

    private static bool IsReserved(string name) => name == "pi" || name == "e" || name == "ans";

    private void Remember(HistoryEntry entry)
    {
        _history.Add(entry);
        if (_history.Count > HistoryLimit)
        {
            _history.RemoveAt(0);
        }
    }
}

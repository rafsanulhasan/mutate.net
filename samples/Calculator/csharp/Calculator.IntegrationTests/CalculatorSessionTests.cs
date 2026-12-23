namespace Calculator.IntegrationTests;

public sealed class CalculatorSessionTests
{
    private readonly CalculatorSession _session = new();

    [Fact]
    public void Keeps_the_last_answer()
    {
        Assert.Equal(0, _session.Answer);
        _session.Evaluate("6 * 7");
        Assert.Equal(42, _session.Answer);
        Assert.Equal(43, _session.Evaluate("ans + 1"));
    }

    [Fact]
    public void Keeps_variables()
    {
        Assert.Equal(6, _session.Evaluate("x = 2 * 3"));
        Assert.Equal(36, _session.Evaluate("x ^ 2"));
        Assert.Equal(7, _session.Evaluate("x = x + 1"));
        Assert.Equal(7, _session.Evaluate("x"));
    }

    [Theory]
    [InlineData("pi")]
    [InlineData("e")]
    [InlineData("ans")]
    public void Constants_cannot_be_changed(string name)
    {
        Assert.Equal($"'{name}' cannot be changed", Assert.Throws<CalculatorException>(() => _session.Evaluate($"{name} = 1")).Message);
    }

    [Fact]
    public void An_assignment_needs_a_name_and_a_value()
    {
        Assert.Throws<CalculatorException>(() => _session.Evaluate("1 = 2"));
        Assert.Throws<CalculatorException>(() => _session.Evaluate("x ="));
    }

    [Fact]
    public void The_memory_adds_subtracts_recalls_and_clears()
    {
        _session.Evaluate("5");
        _session.MemoryAdd();
        _session.MemoryAdd();
        _session.Evaluate("3");
        _session.MemorySubtract();
        Assert.Equal(7, _session.Memory);
        Assert.Equal(7, _session.MemoryRecall());
        Assert.Equal(7, _session.Answer);
        _session.MemoryClear();
        Assert.Equal(0, _session.Memory);
    }

    [Fact]
    public void Keeps_a_history()
    {
        _session.Evaluate(" 1 + 1 ");
        _session.Evaluate("y = 5");
        Assert.Equal([new HistoryEntry("1 + 1", 2), new HistoryEntry("y = 5", 5)], _session.History);
        _session.ClearHistory();
        Assert.Empty(_session.History);
    }

    [Fact]
    public void The_history_drops_its_oldest_line()
    {
        for (int i = 1; i <= CalculatorSession.HistoryLimit; i++)
        {
            _session.Evaluate($"{i}");
        }

        Assert.Equal(20, _session.History.Count);
        Assert.Equal(1, _session.History[0].Result);
        _session.Evaluate("21");
        Assert.Equal(20, _session.History.Count);
        Assert.Equal(2, _session.History[0].Result);
        Assert.Equal(21, _session.History[19].Result);
    }
}

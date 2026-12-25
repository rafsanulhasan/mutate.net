using System.Collections.Immutable;
using Fluxor;

namespace Calculator.Store;

/// <summary>What a calculator shows: the last answer, the memory key, the history and the last error.</summary>
[FeatureState]
public sealed record CalculatorState
{
    public const int HistoryLimit = 20;

    public double Answer { get; init; }

    public double Memory { get; init; }

    public ImmutableList<HistoryEntry> History { get; init; } = [];

    public string? Error { get; init; }

    /// <summary>True from the question to its answer.</summary>
    public bool IsBusy { get; init; }
}

namespace MutateNet.Core;

/// <summary>
/// Score thresholds, as in Stryker: at or above <see cref="High"/> a score is good, at or above <see cref="Low"/> it
/// is a warning, below it is bad, and below <see cref="Break"/> the run fails. Percentages from 0 to 100. Unlike
/// Stryker, break may be above low, so <c>--break-at 90</c> works without raising the other two.
/// </summary>
/// <param name="High">The lowest good score (default 80).</param>
/// <param name="Low">The lowest score that is only a warning (default 60).</param>
/// <param name="Break">The run fails below this score; 0 (the default) never fails.</param>
public sealed record MutationThresholds(double High = 80, double Low = 60, double Break = 0)
{
    /// <summary>Stryker's defaults: high 80, low 60, break off.</summary>
    public static MutationThresholds Default { get; } = new();

    /// <summary>Why the thresholds are not usable, or null when they are.</summary>
    public string? Validate()
    {
        if (High is < 0 or > 100 || Low is < 0 or > 100 || Break is < 0 or > 100 || double.IsNaN(High) || double.IsNaN(Low) || double.IsNaN(Break))
        {
            return "Thresholds must be between 0 and 100.";
        }

        if (Low > High)
        {
            return $"The low threshold ({Low}) must not be above the high threshold ({High}).";
        }

        return null;
    }

    /// <summary>"good" at or above High, "warning" at or above Low, "danger" below it; null for no score.</summary>
    public string? Classify(double? score) =>
        score is not { } value ? null
        : value >= High ? "good"
        : value >= Low ? "warning"
        : "danger";

    /// <summary>True when a break threshold is set and the score is below it. A run without a score never breaks.</summary>
    public bool Breaks(double? score) => Break > 0 && score is { } value && value < Break;
}

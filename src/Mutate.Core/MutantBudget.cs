using System.Globalization;

namespace MutateNet.Core;

/// <summary>
/// Helpers for the mutant and time budgets (<c>--max-mutants</c>, <c>--time-budget</c>): the order that spreads a
/// budget's mutants over files and mutator groups, and the duration syntax.
/// </summary>
public static class MutantBudget
{
    /// <summary>The status reason prefix of mutants a budget left untested; they are <see cref="MutantStatus.Ignored"/>.</summary>
    public const string ReasonPrefix = "Not tested:";

    /// <summary>
    /// Orders <paramref name="items"/> so that any prefix is spread over files and mutator groups: round-robin over
    /// the files (in the order of a hash of their path), and within a file round-robin over its mutator groups (the
    /// mutator id up to the first dot, in name order), each group in the order of its mutants' keys. The keys are
    /// content hashes, so the order looks random but is the same in every run over the same code, and editing one
    /// file does not reshuffle the others.
    /// </summary>
    public static List<T> Spread<T>(IEnumerable<T> items, Func<T, Mutant> mutantOf)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(mutantOf);
        List<List<T>> files = [.. items
            .GroupBy(item => mutantOf(item).FilePath, StringComparer.Ordinal)
            .OrderBy(file => MutantKeyBuilder.Create().Append(file.Key).Build().Value)
            .Select(file => Interleave([.. file
                .GroupBy(item => Group(mutantOf(item).MutatorId), StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => group.OrderBy(item => mutantOf(item).Key.Value).ThenBy(item => mutantOf(item).Id).ToList())]))];
        return Interleave(files);
    }

    /// <summary>The mutator group of a mutator id: the part before the first dot (<c>arith</c> for <c>arith.plus-to-minus</c>).</summary>
    public static string Group(string mutatorId)
    {
        ArgumentNullException.ThrowIfNull(mutatorId);
        int dot = mutatorId.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? mutatorId : mutatorId[..dot];
    }

    /// <summary>
    /// Parses a duration: a number of seconds (<c>300</c>, <c>1.5</c>), units <c>h</c>, <c>m</c>, <c>s</c> and
    /// <c>ms</c> in any combination (<c>90s</c>, <c>5m</c>, <c>1h30m</c>, <c>2m30s</c>), or <c>hh:mm:ss</c>.
    /// The result is above zero.
    /// </summary>
    public static bool TryParseDuration(string? text, out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        if (text is null)
        {
            return false;
        }

        string value = text.Trim().ToLowerInvariant();
        if (double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double seconds))
        {
            return Positive(seconds * 1000, out duration);
        }

        if (value.Contains(':', StringComparison.Ordinal))
        {
            return TimeSpan.TryParseExact(value, ["h\\:mm\\:ss", "m\\:ss"], CultureInfo.InvariantCulture, out duration)
                && duration > TimeSpan.Zero;
        }

        double milliseconds = 0;
        int index = 0;
        string? lastUnit = null;
        while (index < value.Length)
        {
            int start = index;
            while (index < value.Length && (char.IsAsciiDigit(value[index]) || value[index] == '.'))
            {
                index++;
            }

            if (index == start || !double.TryParse(value[start..index], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number))
            {
                return false;
            }

            string unit = value[index..].StartsWith("ms", StringComparison.Ordinal) ? "ms"
                : index < value.Length && value[index] is 'h' or 'm' or 's' ? value[index].ToString() : "";
            // Each unit once, largest first: 1h30m, not 30m1h or 5m5m.
            if (unit.Length == 0 || (lastUnit is not null && Rank(unit) <= Rank(lastUnit)))
            {
                return false;
            }

            milliseconds += number * unit switch { "h" => 3_600_000, "m" => 60_000, "s" => 1000, _ => 1 };
            lastUnit = unit;
            index += unit.Length;
        }

        return Positive(milliseconds, out duration);

        static int Rank(string unit) => unit switch { "h" => 0, "m" => 1, "s" => 2, _ => 3 };

        static bool Positive(double milliseconds, out TimeSpan duration)
        {
            // Longer than a TimeSpan holds is no duration either. Rounded, because 1.007 s is a little less in binary,
            // which TimeSpan.FromMilliseconds would cut to 1.0069999 s.
            duration = milliseconds > TimeSpan.MaxValue.TotalMilliseconds ? TimeSpan.Zero : TimeSpan.FromTicks((long)Math.Round(milliseconds * TimeSpan.TicksPerMillisecond));
            return duration > TimeSpan.Zero;
        }
    }

    /// <summary>A duration the way <see cref="TryParseDuration"/> reads it: <c>1h30m</c>, <c>5m</c>, <c>90s</c> becomes <c>1m30s</c>.</summary>
    public static string FormatDuration(TimeSpan duration)
    {
        var text = new System.Text.StringBuilder();
        if (duration.Days > 0 || duration.Hours > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"{(int)duration.TotalHours}h");
        }

        if (duration.Minutes > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"{duration.Minutes}m");
        }

        if (duration.Seconds > 0 || duration.Milliseconds > 0 || text.Length == 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"{duration.Seconds + duration.Milliseconds / 1000.0:0.###}s");
        }

        return text.ToString();
    }

    /// <summary>Takes one item from each list in turn until all are empty.</summary>
    private static List<T> Interleave<T>(IReadOnlyList<List<T>> lists)
    {
        int total = lists.Sum(l => l.Count);
        var result = new List<T>(total);
        for (int round = 0; result.Count < total; round++)
        {
            foreach (List<T> list in lists)
            {
                if (round < list.Count)
                {
                    result.Add(list[round]);
                }
            }
        }

        return result;
    }
}

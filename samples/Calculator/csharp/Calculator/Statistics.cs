namespace Calculator;

/// <summary>Figures over a list of values.</summary>
public static class Statistics
{
    public static double Sum(IReadOnlyList<double> values)
    {
        double total = 0;
        foreach (double value in values)
        {
            total += value;
        }

        return total;
    }

    public static double Mean(IReadOnlyList<double> values)
    {
        RequireValues(values);
        return Sum(values) / values.Count;
    }

    public static double Median(IReadOnlyList<double> values)
    {
        RequireValues(values);
        double[] sorted = [.. values.Order()];
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    /// <summary>The variance of a whole population.</summary>
    public static double Variance(IReadOnlyList<double> values)
    {
        double mean = Mean(values);
        double total = 0;
        foreach (double value in values)
        {
            total += (value - mean) * (value - mean);
        }

        return total / values.Count;
    }

    public static double StandardDeviation(IReadOnlyList<double> values) => Math.Sqrt(Variance(values));

    public static double Smallest(IReadOnlyList<double> values)
    {
        RequireValues(values);
        double smallest = values[0];
        foreach (double value in values)
        {
            if (value < smallest)
            {
                smallest = value;
            }
        }

        return smallest;
    }

    public static double Largest(IReadOnlyList<double> values)
    {
        RequireValues(values);
        double largest = values[0];
        foreach (double value in values)
        {
            if (value > largest)
            {
                largest = value;
            }
        }

        return largest;
    }

    private static void RequireValues(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            throw new CalculatorException("at least one value is needed");
        }
    }
}

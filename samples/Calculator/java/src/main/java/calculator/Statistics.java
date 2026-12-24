package calculator;

import java.util.List;

/** Figures over a list of values. */
public final class Statistics {
    private Statistics() {
    }

    /** Adds the values up; no values make 0. */
    public static double sum(List<Double> values) {
        double total = 0;
        for (double value : values) {
            total += value;
        }

        return total;
    }

    public static double mean(List<Double> values) {
        requireValues(values);
        return sum(values) / values.size();
    }

    /** The middle value, or the mean of the two middle values. */
    public static double median(List<Double> values) {
        requireValues(values);
        List<Double> sorted = values.stream().sorted().toList();
        int middle = sorted.size() / 2;
        return sorted.size() % 2 == 1 ? sorted.get(middle) : (sorted.get(middle - 1) + sorted.get(middle)) / 2;
    }

    /** The variance of a whole population. */
    public static double variance(List<Double> values) {
        double mean = mean(values);
        double total = 0;
        for (double value : values) {
            total += (value - mean) * (value - mean);
        }

        return total / values.size();
    }

    /** The standard deviation of a whole population. */
    public static double standardDeviation(List<Double> values) {
        return Math.sqrt(variance(values));
    }

    public static double smallest(List<Double> values) {
        requireValues(values);
        double smallest = values.get(0);
        for (double value : values) {
            if (value < smallest) {
                smallest = value;
            }
        }

        return smallest;
    }

    public static double largest(List<Double> values) {
        requireValues(values);
        double largest = values.get(0);
        for (double value : values) {
            if (value > largest) {
                largest = value;
            }
        }

        return largest;
    }

    private static void requireValues(List<Double> values) {
        if (values.isEmpty()) {
            throw new CalculatorException("at least one value is needed");
        }
    }
}

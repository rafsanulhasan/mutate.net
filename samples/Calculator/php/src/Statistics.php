<?php

declare(strict_types=1);

namespace Calculator;

/** Figures over a list of values. */
final class Statistics
{
    /**
     * Adds the values up; no values make 0.
     *
     * @param list<float> $values
     */
    public static function sum(array $values): float
    {
        $total = 0.0;
        foreach ($values as $value) {
            $total += $value;
        }

        return $total;
    }

    /** @param list<float> $values */
    public static function mean(array $values): float
    {
        self::requireValues($values);

        return self::sum($values) / count($values);
    }

    /**
     * The middle value, or the mean of the two middle values.
     *
     * @param list<float> $values
     */
    public static function median(array $values): float
    {
        self::requireValues($values);
        sort($values);
        $middle = intdiv(count($values), 2);
        if (count($values) % 2 === 1) {
            return $values[$middle];
        }

        return ($values[$middle - 1] + $values[$middle]) / 2;
    }

    /**
     * The variance of a whole population.
     *
     * @param list<float> $values
     */
    public static function variance(array $values): float
    {
        $mean = self::mean($values);
        $total = 0.0;
        foreach ($values as $value) {
            $total += ($value - $mean) ** 2;
        }

        return $total / count($values);
    }

    /**
     * The standard deviation of a whole population.
     *
     * @param list<float> $values
     */
    public static function standardDeviation(array $values): float
    {
        return sqrt(self::variance($values));
    }

    /** @param list<float> $values */
    public static function smallest(array $values): float
    {
        self::requireValues($values);
        $smallest = $values[0];
        foreach ($values as $value) {
            if ($value < $smallest) {
                $smallest = $value;
            }
        }

        return $smallest;
    }

    /** @param list<float> $values */
    public static function largest(array $values): float
    {
        self::requireValues($values);
        $largest = $values[0];
        foreach ($values as $value) {
            if ($value > $largest) {
                $largest = $value;
            }
        }

        return $largest;
    }

    /** @param list<float> $values */
    private static function requireValues(array $values): void
    {
        if ($values === []) {
            throw new CalculatorException('at least one value is needed');
        }
    }
}

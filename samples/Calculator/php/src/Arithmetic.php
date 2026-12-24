<?php

declare(strict_types=1);

namespace Calculator;

/** The operations behind the operators and functions. */
final class Arithmetic
{
    /** The largest number whose factorial a float holds. */
    public const LARGEST_FACTORIAL = 170;

    public static function divide(float $left, float $right): float
    {
        if ($right === 0.0) {
            throw new CalculatorException('cannot divide by zero');
        }

        return $left / $right;
    }

    /** The remainder, with the sign of the divisor. */
    public static function modulo(float $left, float $right): float
    {
        if ($right === 0.0) {
            throw new CalculatorException('cannot divide by zero');
        }

        return $left - $right * floor($left / $right);
    }

    public static function power(float $value, float $exponent): float
    {
        if ($value === 0.0 && $exponent < 0) {
            throw new CalculatorException('cannot divide by zero');
        }

        $result = $value ** $exponent;
        if (is_nan($result)) {
            throw new CalculatorException('the power is not a real number');
        }

        return $result;
    }

    public static function squareRoot(float $value): float
    {
        if ($value < 0) {
            throw new CalculatorException('the root of a negative number is not real');
        }

        return sqrt($value);
    }

    public static function logarithm(float $value, float $base): float
    {
        if ($value <= 0 || $base <= 0 || $base === 1.0) {
            throw new CalculatorException('the logarithm is not defined');
        }

        return log($value) / log($base);
    }

    /** The factorial of a whole number from 0 to LARGEST_FACTORIAL. */
    public static function factorial(float $value): float
    {
        if ($value < 0 || $value !== floor($value) || $value > self::LARGEST_FACTORIAL) {
            throw new CalculatorException(sprintf('the factorial needs a whole number from 0 to %d', self::LARGEST_FACTORIAL));
        }

        $result = 1.0;
        for ($i = 2; $i <= $value; $i++) {
            $result *= $i;
        }

        return $result;
    }

    /** The largest number that divides both. */
    public static function greatestCommonDivisor(int $left, int $right): int
    {
        [$a, $b] = [abs($left), abs($right)];
        while ($b !== 0) {
            [$a, $b] = [$b, $a % $b];
        }

        return $a;
    }

    /** The smallest number both divide, or 0 if either is 0. */
    public static function leastCommonMultiple(int $left, int $right): int
    {
        if ($left === 0 || $right === 0) {
            return 0;
        }

        return abs(intdiv($left, self::greatestCommonDivisor($left, $right)) * $right);
    }

    /** Rounds half away from zero. */
    public static function round(float $value, int $digits): float
    {
        if ($digits < 0 || $digits > 15) {
            throw new CalculatorException('round to 0 to 15 digits');
        }

        $scale = 10 ** $digits;
        $shifted = floor(abs($value) * $scale + 0.5) / $scale;

        return $value < 0 ? -$shifted : $shifted;
    }

    public static function isPrime(int $value): bool
    {
        if ($value < 2) {
            return false;
        }

        for ($divisor = 2; $divisor * $divisor <= $value; $divisor++) {
            if ($value % $divisor === 0) {
                return false;
            }
        }

        return true;
    }
}

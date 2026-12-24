<?php

declare(strict_types=1);

namespace Calculator;

/** The functions an expression can call by name. */
final class Functions
{
    /** @param list<float> $arguments */
    public static function call(string $name, array $arguments): float
    {
        [$least, $most] = self::argumentCount($name);
        if (count($arguments) < $least || count($arguments) > $most) {
            throw new CalculatorException("wrong number of arguments for '{$name}'");
        }

        return match ($name) {
            'sqrt' => Arithmetic::squareRoot($arguments[0]),
            'abs' => abs($arguments[0]),
            'sin' => sin($arguments[0]),
            'cos' => cos($arguments[0]),
            'tan' => tan($arguments[0]),
            'ln' => Arithmetic::logarithm($arguments[0], M_E),
            'log' => Arithmetic::logarithm($arguments[0], $arguments[1] ?? 10.0),
            'round' => Arithmetic::round($arguments[0], (int) ($arguments[1] ?? 0)),
            'gcd' => Arithmetic::greatestCommonDivisor((int) $arguments[0], (int) $arguments[1]),
            'lcm' => Arithmetic::leastCommonMultiple((int) $arguments[0], (int) $arguments[1]),
            'sum' => Statistics::sum($arguments),
            'mean' => Statistics::mean($arguments),
            'median' => Statistics::median($arguments),
            'stdev' => Statistics::standardDeviation($arguments),
            'min' => Statistics::smallest($arguments),
            'max' => Statistics::largest($arguments),
            default => throw new CalculatorException("unknown function '{$name}'"),
        };
    }

    /**
     * The least and most arguments a function takes.
     *
     * @return array{int, int}
     */
    private static function argumentCount(string $name): array
    {
        return match ($name) {
            'sqrt', 'abs', 'sin', 'cos', 'tan', 'ln' => [1, 1],
            'log', 'round' => [1, 2],
            'gcd', 'lcm' => [2, 2],
            default => [0, PHP_INT_MAX],
        };
    }
}

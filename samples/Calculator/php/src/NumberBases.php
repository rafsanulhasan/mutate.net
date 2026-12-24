<?php

declare(strict_types=1);

namespace Calculator;

/** Writes and reads whole numbers in base 2 to 36. */
final class NumberBases
{
    private const DIGITS = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ';

    public static function format(int $value, int $base): string
    {
        self::requireBase($base);
        if ($value === 0) {
            return '0';
        }

        // The digits come from the signed value: the smallest int has no positive counterpart.
        $text = '';
        for ($rest = $value; $rest !== 0; $rest = intdiv($rest, $base)) {
            $text = self::DIGITS[abs($rest % $base)] . $text;
        }

        return $value < 0 ? '-' . $text : $text;
    }

    public static function parse(string $text, int $base): int
    {
        self::requireBase($base);
        $negative = str_starts_with($text, '-');
        $rest = $negative ? substr($text, 1) : $text;
        if ($rest === '') {
            throw new CalculatorException('a number needs digits');
        }

        $value = 0;
        foreach (mb_str_split(mb_strtoupper($rest)) as $c) {
            $digit = strpos(self::DIGITS, $c);
            if ($digit === false || $digit >= $base) {
                throw new CalculatorException("'{$c}' is not a digit in base {$base}");
            }

            $value = $value * $base + $digit;
        }

        return $negative ? -$value : $value;
    }

    private static function requireBase(int $base): void
    {
        if ($base < 2 || $base > 36) {
            throw new CalculatorException('the base must be 2 to 36');
        }
    }
}

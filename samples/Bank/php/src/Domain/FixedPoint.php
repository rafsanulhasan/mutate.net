<?php

declare(strict_types=1);

namespace Bank\Domain;

/** Whole-number arithmetic and text for values with a fixed number of decimals, so that no money is ever a float. */
final class FixedPoint
{
    /** Divides by a positive number and rounds half to even. */
    public static function divide(int $dividend, int $divisor): int
    {
        $quotient = intdiv($dividend, $divisor);
        $rest = $dividend % $divisor;
        if ($rest < 0) {
            $quotient--;
            $rest += $divisor;
        }

        if (2 * $rest > $divisor || (2 * $rest === $divisor && $quotient % 2 !== 0)) {
            $quotient++;
        }

        return $quotient;
    }

    /** Divides by a positive number and rounds half away from zero, as amounts are shown. */
    public static function divideForDisplay(int $dividend, int $divisor): int
    {
        if ($dividend < 0) {
            return -self::divideForDisplay(-$dividend, $divisor);
        }

        return intdiv($dividend + intdiv($divisor, 2), $divisor);
    }

    /** Writes a whole number of units of 10^-places. */
    public static function format(int $value, int $places): string
    {
        $sign = $value < 0 ? '-' : '';
        $value = abs($value);
        if ($places === 0) {
            return $sign . $value;
        }

        $unit = 10 ** $places;

        return sprintf('%s%d.%0*d', $sign, intdiv($value, $unit), $places, $value % $unit);
    }

    /** Puts a comma between the thousands: 1234.50 becomes 1,234.50. */
    public static function groupThousands(string $number): string
    {
        $sign = str_starts_with($number, '-') ? '-' : '';
        [$whole, $fraction] = array_pad(explode('.', substr($number, strlen($sign))), 2, null);
        for ($i = strlen($whole) - 3; $i > 0; $i -= 3) {
            $whole = substr($whole, 0, $i) . ',' . substr($whole, $i);
        }

        return $fraction === null ? $sign . $whole : "{$sign}{$whole}.{$fraction}";
    }
}

<?php

declare(strict_types=1);

namespace Bank\Domain;

/** Rates for interest, fees and exchange are ints in millionths: 39_000 is 3.90 %. */
final class Rate
{
    /** A rate of 1, or 100 %. */
    public const SCALE = 1_000_000;

    /** Writes 39_000 as "3.90 %", rounded half away from zero. */
    public static function percent(int $rate): string
    {
        return FixedPoint::format(FixedPoint::divideForDisplay($rate, intdiv(self::SCALE, 100_00)), 2) . ' %';
    }
}

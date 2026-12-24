<?php

declare(strict_types=1);

namespace Bank\Domain;

/** Amounts are ints in cents, whatever the currency: 1_234_50 is 1,234.50. */
final class Amount
{
    /** Writes 1234.50. */
    public static function format(int $cents): string
    {
        return FixedPoint::format($cents, 2);
    }

    /** Writes 1,234.50. */
    public static function formatGrouped(int $cents): string
    {
        return FixedPoint::groupThousands(self::format($cents));
    }
}

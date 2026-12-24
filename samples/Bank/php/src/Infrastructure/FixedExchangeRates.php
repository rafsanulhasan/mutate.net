<?php

declare(strict_types=1);

namespace Bank\Infrastructure;

use Bank\Application\ExchangeRates;
use Bank\Domain\FixedPoint;
use Bank\Domain\Rate;

/** Quotes from a fixed table. */
final class FixedExchangeRates implements ExchangeRates
{
    /** What one unit of a currency is worth in euro. */
    private const TO_EURO = [
        'USD' => 920_000,
        'GBP' => 1_170_000,
        'CHF' => 1_050_000,
        'SEK' => 87_000,
        'JPY' => 6_100,
    ];

    /** Quotes a rate to 6 decimals. */
    public function rate(string $from, string $to): ?int
    {
        if ($from === $to) {
            return Rate::SCALE;
        }

        $fromRate = self::TO_EURO[$from] ?? null;
        $toRate = self::TO_EURO[$to] ?? null;

        return match (true) {
            $to === 'EUR' && $fromRate !== null => $fromRate,
            $from === 'EUR' && $toRate !== null => FixedPoint::divide(Rate::SCALE * Rate::SCALE, $toRate),
            $fromRate !== null && $toRate !== null => FixedPoint::divide($fromRate * Rate::SCALE, $toRate),
            default => null,
        };
    }
}

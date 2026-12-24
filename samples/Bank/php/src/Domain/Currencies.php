<?php

declare(strict_types=1);

namespace Bank\Domain;

/** The currencies the bank holds accounts in, with their decimal places. */
final class Currencies
{
    /** The currency of the bank's home market. */
    public const DEFAULT = 'EUR';

    private const DEFAULT_PLACES = 2;

    private const PLACES = [
        'EUR' => 2,
        'USD' => 2,
        'GBP' => 2,
        'CHF' => 2,
        'JPY' => 0,
        'SEK' => 2,
    ];

    public static function isSupported(string $code): bool
    {
        return isset(self::PLACES[$code]);
    }

    /** The number of decimals amounts in a currency are rounded to. */
    public static function decimalPlaces(string $code): int
    {
        return self::PLACES[$code] ?? self::DEFAULT_PLACES;
    }

    /**
     * The supported currencies, in alphabetical order.
     *
     * @return list<string>
     */
    public static function all(): array
    {
        $codes = array_keys(self::PLACES);
        sort($codes);

        return $codes;
    }

    /** Divides a number of cents by a divisor and rounds half to even, to the places of the currency. */
    public static function round(int $cents, int $divisor, string $currency): int
    {
        $unit = 10 ** (2 - self::decimalPlaces($currency));

        return FixedPoint::divide($cents, $divisor * $unit) * $unit;
    }
}

<?php

declare(strict_types=1);

namespace Bank\Application;

/** Quotes what one unit of a currency is worth in another. */
interface ExchangeRates
{
    /** The rate, or null when there is none. */
    public function rate(string $from, string $to): ?int;
}

<?php

declare(strict_types=1);

namespace Bank\Application;

use Bank\Domain\LedgerEntry;

/** Keeps the bookings. */
interface Ledger
{
    public function post(LedgerEntry $entry): void;

    /**
     * The bookings of an account, the oldest first.
     *
     * @return list<LedgerEntry>
     */
    public function forAccount(string $accountId): array;
}

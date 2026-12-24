<?php

declare(strict_types=1);

namespace Bank\Infrastructure;

use Bank\Application\Ledger;
use Bank\Domain\LedgerEntry;

/** Keeps the bookings in memory. */
final readonly class InMemoryLedger implements Ledger
{
    /** @var InMemoryStore<LedgerEntry> */
    private InMemoryStore $entries;

    public function __construct(Options $options)
    {
        $this->entries = new InMemoryStore($options);
    }

    public function post(LedgerEntry $entry): void
    {
        $this->entries->put($entry->id, $entry);
    }

    public function forAccount(string $accountId): array
    {
        $entries = $this->entries->where(fn (LedgerEntry $e): bool => $e->accountId === $accountId);
        usort($entries, fn (LedgerEntry $a, LedgerEntry $b): int => $a->bookedAt <=> $b->bookedAt);

        return $entries;
    }
}

<?php

declare(strict_types=1);

namespace Bank\Domain;

/** One booking on an account. */
final readonly class LedgerEntry
{
    public function __construct(
        public string $id,
        public string $accountId,
        public int $amount,
        public string $currency,
        public EntryKind $kind,
        public \DateTimeImmutable $bookedAt,
        public string $description,
    ) {
    }

    public function isCredit(): bool
    {
        return $this->kind === EntryKind::Deposit || $this->kind === EntryKind::TransferIn || $this->kind === EntryKind::Interest;
    }

    /** The change of the balance. */
    public function signedAmount(): int
    {
        return $this->isCredit() ? $this->amount : -$this->amount;
    }
}

<?php

declare(strict_types=1);

namespace Bank\Application\Transfers;

/** What a transfer booked. */
final readonly class TransferReceipt
{
    public function __construct(
        public string $id,
        public int $debited,
        public int $credited,
        public int $fee,
        public int $rate,
    ) {
    }
}

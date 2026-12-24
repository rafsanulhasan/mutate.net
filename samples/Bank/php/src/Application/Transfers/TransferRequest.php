<?php

declare(strict_types=1);

namespace Bank\Application\Transfers;

/** Asks to move an amount, in the currency of the account it leaves. */
final readonly class TransferRequest
{
    public function __construct(
        public string $from,
        public string $to,
        public int $amount,
        public string $reference,
        public bool $instant = false,
    ) {
    }
}

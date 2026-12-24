<?php

declare(strict_types=1);

namespace Bank\Application\Accounts;

use Bank\Domain\AccountStatus;

/** An account as its holder sees it. */
final readonly class AccountSummary
{
    public function __construct(
        public string $id,
        public string $product,
        public string $currency,
        public int $balance,
        public int $available,
        public AccountStatus $status,
    ) {
    }
}

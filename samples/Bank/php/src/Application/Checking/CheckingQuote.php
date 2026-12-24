<?php

declare(strict_types=1);

namespace Bank\Application\Checking;

use Bank\Domain\ProductTier;

/** An offer to a customer. */
final readonly class CheckingQuote
{
    public function __construct(
        public string $customerId,
        public int $amount,
        public int $termMonths,
        public int $rate,
        public int $monthlyAmount,
        public ProductTier $tier,
        public bool $manualReview,
    ) {
    }
}

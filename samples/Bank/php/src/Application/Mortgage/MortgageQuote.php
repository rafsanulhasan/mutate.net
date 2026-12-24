<?php

declare(strict_types=1);

namespace Bank\Application\Mortgage;

use Bank\Domain\ProductTier;

/** An offer to a customer. */
final readonly class MortgageQuote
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

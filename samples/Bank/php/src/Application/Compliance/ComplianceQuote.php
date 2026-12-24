<?php

declare(strict_types=1);

namespace Bank\Application\Compliance;

use Bank\Domain\ProductTier;

/** An offer to a customer. */
final readonly class ComplianceQuote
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

<?php

declare(strict_types=1);

namespace Bank\Application\Rewards;

use Bank\Domain\ProductTier;

/** An offer to a customer. */
final readonly class RewardsQuote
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

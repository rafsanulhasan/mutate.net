<?php

declare(strict_types=1);

namespace Bank\Domain\Products;

use Bank\Domain\Customer;
use Bank\Domain\Date;
use Bank\Domain\ProductTier;
use Bank\Domain\RiskRating;
use Bank\Domain\Segment;

/** Tells who may hold a Foreign Exchange product, and on which terms. */
final class ForeignExchangePolicy implements ProductPolicy
{
    public const MIN_AGE = 18;
    public const MAX_AGE = 120;

    private const COUNTRIES = ['NL', 'BE', 'DE', 'FR'];

    public function isEligible(Customer $customer, Date $today): bool
    {
        $age = $customer->ageOn($today);
        if ($age < self::MIN_AGE || $age > self::MAX_AGE) {
            return false;
        }

        if ($customer->risk === RiskRating::Prohibited) {
            return false;
        }

        return in_array($customer->country, self::COUNTRIES, true);
    }

    public function tierFor(Customer $customer, int $amount): ProductTier
    {
        return match ($customer->segment) {
            Segment::Premier => $amount >= 30_000_00 ? ProductTier::Gold : ProductTier::Silver,
            Segment::Business => $amount >= 60_000_00 ? ProductTier::Gold : ProductTier::Silver,
            Segment::Retail => $amount >= 7_500_00 ? ProductTier::Silver : ProductTier::Bronze,
        };
    }

    public function tierDiscount(ProductTier $tier): int
    {
        return match ($tier) {
            ProductTier::Gold => 10_000, // 1.00 %
            ProductTier::Silver => 5_000, // 0.50 %
            ProductTier::Bronze => 0,
        };
    }

    public function needsManualReview(Customer $customer, int $amount): bool
    {
        return $customer->risk === RiskRating::High || ($customer->risk === RiskRating::Medium && $amount > 90_000_00);
    }
}

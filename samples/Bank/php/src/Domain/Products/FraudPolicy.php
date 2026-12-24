<?php

declare(strict_types=1);

namespace Bank\Domain\Products;

use Bank\Domain\Customer;
use Bank\Domain\Date;
use Bank\Domain\ProductTier;
use Bank\Domain\RiskRating;
use Bank\Domain\Segment;

/** Tells who may hold a Fraud product, and on which terms. */
final class FraudPolicy implements ProductPolicy
{
    public const MIN_AGE = 0;
    public const MAX_AGE = 150;

    private const COUNTRIES = ['NL', 'BE', 'DE', 'FR', 'LU', 'IT', 'ES'];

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
            Segment::Premier => $amount >= 20_000_00 ? ProductTier::Gold : ProductTier::Silver,
            Segment::Business => $amount >= 40_000_00 ? ProductTier::Gold : ProductTier::Silver,
            Segment::Retail => $amount >= 5_000_00 ? ProductTier::Silver : ProductTier::Bronze,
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
        return $customer->risk === RiskRating::High || ($customer->risk === RiskRating::Medium && $amount > 60_000_00);
    }
}

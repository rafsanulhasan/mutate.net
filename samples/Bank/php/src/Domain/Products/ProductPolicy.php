<?php

declare(strict_types=1);

namespace Bank\Domain\Products;

use Bank\Domain\Customer;
use Bank\Domain\Date;
use Bank\Domain\ProductTier;

/** Who may hold a product, and on which terms. */
interface ProductPolicy
{
    /** Whether the customer may hold the product. */
    public function isEligible(Customer $customer, Date $today): bool;

    /** The tier the customer gets for an amount. */
    public function tierFor(Customer $customer, int $amount): ProductTier;

    /** The advantage in rate of a tier. */
    public function tierDiscount(ProductTier $tier): int;

    /** Whether someone has to look at the request. */
    public function needsManualReview(Customer $customer, int $amount): bool;
}

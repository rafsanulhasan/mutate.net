<?php

declare(strict_types=1);

namespace Bank\Application;

use Bank\Domain\Date;
use Bank\Domain\ProductTier;

/** A product held by a customer, kept by the product's own repository. */
final readonly class ProductContract
{
    public function __construct(
        public string $id,
        public string $customerId,
        public string $accountId,
        public string $product,
        public int $amount,
        public int $termMonths,
        public int $rate,
        public ProductTier $tier,
        public Date $startsOn,
    ) {
    }

    /** The first day after the term; a contract without a term does not end. */
    public function endsOn(): Date
    {
        return $this->termMonths === 0 ? Date::max() : $this->startsOn->addMonths($this->termMonths);
    }

    /** Whether a day is within the term. */
    public function isActiveOn(Date $day): bool
    {
        return $day->days >= $this->startsOn->days && $day->days < $this->endsOn()->days;
    }
}

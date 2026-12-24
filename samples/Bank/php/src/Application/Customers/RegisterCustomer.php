<?php

declare(strict_types=1);

namespace Bank\Application\Customers;

use Bank\Domain\Date;
use Bank\Domain\Segment;

/** A request to become a customer. */
final readonly class RegisterCustomer
{
    public function __construct(
        public string $name,
        public Date $dateOfBirth,
        public string $country,
        public Segment $segment,
        public int $monthlyIncome,
    ) {
    }
}

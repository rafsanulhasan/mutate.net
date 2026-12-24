<?php

declare(strict_types=1);

namespace Bank\Application\Reporting;

/** What one customer holds in contracts. */
final readonly class CustomerExposure
{
    public function __construct(public string $customerId, public int $amount)
    {
    }
}

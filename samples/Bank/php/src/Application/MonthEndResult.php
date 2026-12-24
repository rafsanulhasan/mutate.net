<?php

declare(strict_types=1);

namespace Bank\Application;

/** What month-end processing booked for one product. */
final readonly class MonthEndResult
{
    public function __construct(
        public string $product,
        public int $contracts,
        public int $credited,
        public int $charged,
    ) {
    }

    /** What the customers gained. */
    public function net(): int
    {
        return $this->credited - $this->charged;
    }
}

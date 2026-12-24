<?php

declare(strict_types=1);

namespace Bank\Application\Reporting;

/** The active contracts of one product. */
final readonly class ExposureLine
{
    public function __construct(
        public string $product,
        public int $contracts,
        public int $amount,
        public int $averageRate,
    ) {
    }
}

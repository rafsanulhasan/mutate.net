<?php

declare(strict_types=1);

namespace Bank\Application\Mortgage;

/** A contract as text, for a screen or a letter. */
final readonly class MortgageView
{
    public function __construct(
        public string $reference,
        public string $amount,
        public string $rate,
        public string $tier,
        public string $term,
        public string $status,
    ) {
    }
}

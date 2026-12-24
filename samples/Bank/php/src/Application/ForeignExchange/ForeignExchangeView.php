<?php

declare(strict_types=1);

namespace Bank\Application\ForeignExchange;

/** A contract as text, for a screen or a letter. */
final readonly class ForeignExchangeView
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

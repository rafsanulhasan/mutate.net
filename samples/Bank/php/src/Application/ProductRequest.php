<?php

declare(strict_types=1);

namespace Bank\Application;

use Ramsey\Uuid\Uuid;

/** A request for a product. */
final readonly class ProductRequest
{
    public function __construct(
        public string $customerId = Uuid::NIL,
        public int $amount = 0,
        public int $termMonths = 0,
        public string $currency = 'EUR',
        public string $purpose = '',
    ) {
    }
}

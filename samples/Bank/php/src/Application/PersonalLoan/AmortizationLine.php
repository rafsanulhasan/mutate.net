<?php

declare(strict_types=1);

namespace Bank\Application\PersonalLoan;

/** One month of a repayment schedule. */
final readonly class AmortizationLine
{
    public function __construct(
        public int $month,
        public int $payment,
        public int $interest,
        public int $principal,
        public int $remaining,
    ) {
    }
}

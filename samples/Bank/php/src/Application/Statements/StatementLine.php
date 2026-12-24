<?php

declare(strict_types=1);

namespace Bank\Application\Statements;

use Bank\Domain\Date;

/** One booking on a statement, with the balance after it. */
final readonly class StatementLine
{
    public function __construct(
        public Date $date,
        public string $description,
        public int $amount,
        public int $balance,
    ) {
    }
}

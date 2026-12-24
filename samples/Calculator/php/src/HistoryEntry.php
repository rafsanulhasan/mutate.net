<?php

declare(strict_types=1);

namespace Calculator;

/** One line of the history. */
final readonly class HistoryEntry
{
    public function __construct(public string $expression, public float $result)
    {
    }
}

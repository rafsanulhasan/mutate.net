<?php

declare(strict_types=1);

namespace Calculator;

/** One piece of an expression, and where it starts. */
final readonly class Token
{
    public function __construct(
        public TokenKind $kind,
        public string $text,
        public float $value,
        public int $position,
    ) {
    }
}

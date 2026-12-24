<?php

declare(strict_types=1);

namespace Bank\Domain;

/** Amounts in different currencies were combined. */
final class CurrencyMismatchException extends \DomainException
{
    public function __construct(public readonly string $left, public readonly string $right)
    {
        parent::__construct("Cannot combine {$left} and {$right}.");
    }
}

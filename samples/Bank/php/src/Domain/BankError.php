<?php

declare(strict_types=1);

namespace Bank\Domain;

/** A validation or business error, by code. */
final readonly class BankError
{
    public function __construct(public string $code, public string $message)
    {
    }
}

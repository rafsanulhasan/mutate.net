<?php

declare(strict_types=1);

namespace Bank\Domain;

/** The bank refuses a request, for one or more reasons. */
final class BankException extends \RuntimeException
{
    /** @var non-empty-list<BankError> */
    public readonly array $errors;

    public function __construct(BankError $error, BankError ...$more)
    {
        $this->errors = [$error, ...array_values($more)];
        parent::__construct(implode(' ', array_column($this->errors, 'message')));
    }

    public static function because(string $code, string $message): self
    {
        return new self(new BankError($code, $message));
    }

    public static function notFound(string $what): self
    {
        return self::because("{$what}.notFound", "{$what} was not found.");
    }

    public function hasCode(string $code): bool
    {
        return in_array($code, array_column($this->errors, 'code'), true);
    }
}

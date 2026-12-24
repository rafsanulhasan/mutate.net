<?php

declare(strict_types=1);

namespace Bank\Domain;

/** An operation needs an account that is open. */
final class AccountNotOpenException extends \DomainException
{
    public function __construct(public readonly string $accountId, public readonly AccountStatus $status)
    {
        parent::__construct("Account {$accountId} is {$status->name}.");
    }
}

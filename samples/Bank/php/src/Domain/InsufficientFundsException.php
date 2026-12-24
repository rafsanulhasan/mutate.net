<?php

declare(strict_types=1);

namespace Bank\Domain;

/** An account cannot cover a debit. */
final class InsufficientFundsException extends \DomainException
{
    public function __construct(
        public readonly string $accountId,
        public readonly int $requested,
        public readonly int $available,
    ) {
        parent::__construct(sprintf(
            'Account %s has %s available, %s requested.',
            $accountId,
            Amount::format($available),
            Amount::format($requested),
        ));
    }
}

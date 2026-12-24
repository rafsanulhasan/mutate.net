<?php

declare(strict_types=1);

namespace Bank\Domain;

/** An account, with its balance and status. */
final class Account
{
    private int $balance = 0;

    private AccountStatus $status = AccountStatus::Open;

    public function __construct(
        public readonly string $id,
        public readonly string $customerId,
        public readonly string $product,
        public readonly string $currency,
        public readonly Date $openedOn,
        private int $overdraftLimit = 0,
    ) {
    }

    /** How far the balance may go below zero. */
    public function overdraftLimit(): int
    {
        return $this->overdraftLimit;
    }

    public function balance(): int
    {
        return $this->balance;
    }

    public function status(): AccountStatus
    {
        return $this->status;
    }

    /** What can be debited. */
    public function available(): int
    {
        return $this->balance + $this->overdraftLimit;
    }

    public function credit(int $amount): void
    {
        $this->ensureOpen();
        if ($amount <= 0) {
            throw new \InvalidArgumentException('A credit must be positive.');
        }

        $this->balance += $amount;
    }

    /** Takes off the balance, down to the overdraft limit. */
    public function debit(int $amount): void
    {
        $this->ensureOpen();
        if ($amount <= 0) {
            throw new \InvalidArgumentException('A debit must be positive.');
        }

        if ($amount > $this->available()) {
            throw new InsufficientFundsException($this->id, $amount, $this->available());
        }

        $this->balance -= $amount;
    }

    /** Stops bookings. */
    public function freeze(): void
    {
        if ($this->status === AccountStatus::Closed) {
            throw new AccountNotOpenException($this->id, $this->status);
        }

        $this->status = AccountStatus::Frozen;
    }

    /** Allows bookings again. */
    public function unfreeze(): void
    {
        if ($this->status === AccountStatus::Frozen) {
            $this->status = AccountStatus::Open;
        }
    }

    /** Closes an empty account. */
    public function close(): void
    {
        if ($this->balance !== 0) {
            throw new \LogicException('The account still holds a balance.');
        }

        $this->status = AccountStatus::Closed;
    }

    public function changeOverdraft(int $limit): void
    {
        if ($limit < 0) {
            throw new \InvalidArgumentException('An overdraft limit cannot be negative.');
        }

        if ($this->balance < -$limit) {
            throw new \LogicException('The balance is below the new limit.');
        }

        $this->overdraftLimit = $limit;
    }

    private function ensureOpen(): void
    {
        if ($this->status !== AccountStatus::Open) {
            throw new AccountNotOpenException($this->id, $this->status);
        }
    }
}

<?php

declare(strict_types=1);

namespace Bank\Infrastructure;

use Bank\Application\AccountRepository;
use Bank\Domain\Account;

/** Keeps the accounts in memory. */
final readonly class InMemoryAccountRepository implements AccountRepository
{
    /** @var InMemoryStore<Account> */
    private InMemoryStore $accounts;

    public function __construct(Options $options)
    {
        $this->accounts = new InMemoryStore($options);
    }

    public function get(string $id): ?Account
    {
        return $this->accounts->find($id);
    }

    public function add(Account $account): void
    {
        $this->accounts->put($account->id, $account);
    }

    public function byCustomer(string $customerId): array
    {
        return $this->accounts->where(fn (Account $a): bool => $a->customerId === $customerId);
    }

    public function all(): array
    {
        return $this->accounts->all();
    }
}

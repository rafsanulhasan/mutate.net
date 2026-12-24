<?php

declare(strict_types=1);

namespace Bank\Application;

use Bank\Domain\Account;

/** Keeps the accounts. */
interface AccountRepository
{
    public function get(string $id): ?Account;

    public function add(Account $account): void;

    /** @return list<Account> */
    public function byCustomer(string $customerId): array;

    /** @return list<Account> */
    public function all(): array;
}

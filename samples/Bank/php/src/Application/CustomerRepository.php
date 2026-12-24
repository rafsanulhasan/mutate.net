<?php

declare(strict_types=1);

namespace Bank\Application;

use Bank\Domain\Customer;

/** Keeps the customers. */
interface CustomerRepository
{
    public function get(string $id): ?Customer;

    public function add(Customer $customer): void;

    public function update(Customer $customer): void;

    /** @return list<Customer> */
    public function all(): array;
}

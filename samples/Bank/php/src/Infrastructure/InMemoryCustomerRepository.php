<?php

declare(strict_types=1);

namespace Bank\Infrastructure;

use Bank\Application\CustomerRepository;
use Bank\Domain\Customer;

/** Keeps the customers in memory. */
final readonly class InMemoryCustomerRepository implements CustomerRepository
{
    /** @var InMemoryStore<Customer> */
    private InMemoryStore $customers;

    public function __construct(Options $options)
    {
        $this->customers = new InMemoryStore($options);
    }

    public function get(string $id): ?Customer
    {
        return $this->customers->find($id);
    }

    public function add(Customer $customer): void
    {
        $this->customers->put($customer->id, $customer);
    }

    public function update(Customer $customer): void
    {
        $this->customers->put($customer->id, $customer);
    }

    public function all(): array
    {
        return $this->customers->all();
    }
}

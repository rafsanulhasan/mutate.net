<?php

declare(strict_types=1);

namespace Bank\Infrastructure;

use Bank\Application\ContractRepository;
use Bank\Application\ProductContract;

/** Keeps the contracts of one product in memory. */
final readonly class InMemoryContractRepository implements ContractRepository
{
    /** @var InMemoryStore<ProductContract> */
    private InMemoryStore $contracts;

    public function __construct(private string $product, Options $options)
    {
        $this->contracts = new InMemoryStore($options);
    }

    public function product(): string
    {
        return $this->product;
    }

    public function add(ProductContract $contract): void
    {
        $this->contracts->put($contract->id, $contract);
    }

    public function all(): array
    {
        return $this->contracts->all();
    }

    public function byCustomer(string $customerId): array
    {
        return $this->contracts->where(fn (ProductContract $c): bool => $c->customerId === $customerId);
    }
}

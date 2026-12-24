<?php

declare(strict_types=1);

namespace Bank\Application;

/** Keeps the contracts of one product. */
interface ContractRepository
{
    public function product(): string;

    public function add(ProductContract $contract): void;

    /** @return list<ProductContract> */
    public function all(): array;

    /** @return list<ProductContract> */
    public function byCustomer(string $customerId): array;
}

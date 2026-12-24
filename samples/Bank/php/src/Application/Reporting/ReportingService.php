<?php

declare(strict_types=1);

namespace Bank\Application\Reporting;

use Bank\Application\Clock;
use Bank\Application\ContractRepository;
use Bank\Application\CustomerRepository;
use Bank\Domain\FixedPoint;
use Bank\Domain\RiskRating;

/** Works out portfolio figures across products, for management reports. */
final readonly class ReportingService
{
    /** @param list<ContractRepository> $stores the contracts of every product */
    public function __construct(
        private array $stores,
        private CustomerRepository $customers,
        private Clock $clock,
    ) {
    }

    /**
     * Adds up the active contracts by product, with their average rate to 4 decimals.
     *
     * @return list<ExposureLine>
     */
    public function exposure(): array
    {
        $stores = $this->stores;
        usort($stores, fn (ContractRepository $a, ContractRepository $b): int => $a->product() <=> $b->product());
        $today = $this->clock->today();
        $lines = [];
        foreach ($stores as $store) {
            $contracts = $amount = $weighted = 0;
            foreach ($store->all() as $contract) {
                if ($contract->isActiveOn($today)) {
                    $contracts++;
                    $amount += $contract->amount;
                    $weighted += $contract->rate * $contract->amount;
                }
            }

            if ($contracts === 0) {
                continue;
            }

            $averageRate = $amount === 0 ? 0 : FixedPoint::divide($weighted, $amount * 100) * 100;
            $lines[] = new ExposureLine($store->product(), $contracts, $amount, $averageRate);
        }

        return $lines;
    }

    /**
     * Adds up the contracts by the rating of their customer; an unknown customer counts as high risk.
     *
     * @return array<string, int> the amounts by the name of the rating
     */
    public function exposureByRisk(): array
    {
        $risk = array_column($this->customers->all(), 'risk', 'id');
        $totals = [];
        foreach ($this->stores as $store) {
            foreach ($store->all() as $contract) {
                $rating = ($risk[$contract->customerId] ?? RiskRating::High)->name;
                $totals[$rating] = ($totals[$rating] ?? 0) + $contract->amount;
            }
        }

        return $totals;
    }

    /**
     * The customers with the largest contracts, the largest first.
     *
     * @return list<CustomerExposure>
     */
    public function topCustomers(int $count): array
    {
        if ($count <= 0) {
            throw new \InvalidArgumentException('The count must be positive.');
        }

        $amounts = [];
        foreach ($this->stores as $store) {
            foreach ($store->all() as $contract) {
                $amounts[$contract->customerId] = ($amounts[$contract->customerId] ?? 0) + $contract->amount;
            }
        }

        $top = [];
        foreach ($amounts as $id => $amount) {
            $top[] = new CustomerExposure($id, $amount);
        }

        usort($top, fn (CustomerExposure $a, CustomerExposure $b): int => [$b->amount, $a->customerId] <=> [$a->amount, $b->customerId]);

        return array_slice($top, 0, $count);
    }
}

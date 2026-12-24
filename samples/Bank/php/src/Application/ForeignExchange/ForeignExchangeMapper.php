<?php

declare(strict_types=1);

namespace Bank\Application\ForeignExchange;

use Bank\Application\ProductContract;
use Bank\Domain\Amount;
use Bank\Domain\Date;
use Bank\Domain\Rate;

/** Writes out contracts. */
final class ForeignExchangeMapper
{
    /** Writes out a contract as it stands today. */
    public static function toView(ProductContract $contract, Date $today): ForeignExchangeView
    {
        $months = $contract->termMonths;
        $term = match (true) {
            $months === 0 => 'open-ended',
            $months === 1 => '1 month',
            $months < 12 => "{$months} months",
            $months % 12 === 0 => sprintf('%d years', intdiv($months, 12)),
            default => sprintf('%d years %d months', intdiv($months, 12), $months % 12),
        };
        $status = match (true) {
            $contract->isActiveOn($today) => 'active',
            $today->days < $contract->startsOn->days => 'pending',
            default => 'ended',
        };

        return new ForeignExchangeView(
            reference: ForeignExchangeService::PRODUCT_CODE . '-' . strtoupper(substr($contract->id, 0, 8)),
            amount: Amount::formatGrouped($contract->amount),
            rate: Rate::percent($contract->rate),
            tier: strtolower($contract->tier->name),
            term: $term,
            status: $status,
        );
    }

    /**
     * Writes out contracts, the largest first.
     *
     * @param list<ProductContract> $contracts
     *
     * @return list<ForeignExchangeView>
     */
    public static function toViews(array $contracts, Date $today): array
    {
        usort($contracts, fn (ProductContract $a, ProductContract $b): int => [$b->amount, $a->startsOn->days] <=> [$a->amount, $b->startsOn->days]);

        return array_map(fn (ProductContract $contract): ForeignExchangeView => self::toView($contract, $today), $contracts);
    }
}

<?php

declare(strict_types=1);

namespace Bank\Tests\Integration\Journeys;

use Bank\Application;
use Bank\Application\MonthEndResult;
use Bank\Application\ProductContract;
use Bank\Application\ProductRequest;
use Bank\Bank;
use Bank\Domain\Customer;
use Bank\Domain\Date;

/** One product through its public services, so that a journey can be told once and run for all twelve. */
final readonly class Product
{
    /**
     * @param \Closure(ProductRequest): ProductContract $open
     * @param \Closure(): int                           $portfolio
     * @param \Closure(): array<string, int>            $tierMix
     * @param \Closure(Date): MonthEndResult            $applyMonthEnd
     * @param \Closure(list<ProductContract>, Date): list<object> $toViews
     */
    private function __construct(
        private string $code,
        public \Closure $open,
        public \Closure $portfolio,
        public \Closure $tierMix,
        public \Closure $applyMonthEnd,
        private \Closure $toViews,
    ) {
    }

    public static function of(string $code, Bank $bank): self
    {
        [$service, $toViews] = match ($code) {
            'SAV7' => [$bank->savings, Application\Savings\SavingsMapper::toViews(...)],
            'CHE8' => [$bank->checking, Application\Checking\CheckingMapper::toViews(...)],
            'TER11' => [$bank->termDeposit, Application\TermDeposit\TermDepositMapper::toViews(...)],
            'REW7' => [$bank->rewards, Application\Rewards\RewardsMapper::toViews(...)],
            'MOR8' => [$bank->mortgage, Application\Mortgage\MortgageMapper::toViews(...)],
            'PER12' => [$bank->personalLoan, Application\PersonalLoan\PersonalLoanMapper::toViews(...)],
            'CAR7' => [$bank->carLoan, Application\CarLoan\CarLoanMapper::toViews(...)],
            'CRE10' => [$bank->creditCard, Application\CreditCard\CreditCardMapper::toViews(...)],
            'PAY8' => [$bank->payments, Application\Payments\PaymentsMapper::toViews(...)],
            'FRA5' => [$bank->fraud, Application\Fraud\FraudMapper::toViews(...)],
            'FOR15' => [$bank->foreignExchange, Application\ForeignExchange\ForeignExchangeMapper::toViews(...)],
            'COM10' => [$bank->compliance, Application\Compliance\ComplianceMapper::toViews(...)],
        };

        return new self(
            $code,
            $service->open(...),
            $service->portfolio(...),
            $service->tierMix(...),
            $service->applyMonthEnd(...),
            $toViews,
        );
    }

    /** A term the product allows. */
    public static function termOf(string $code): int
    {
        return match ($code) {
            'TER11', 'PER12', 'CAR7', 'CRE10' => 36,
            'MOR8' => 66,
            default => 0,
        };
    }

    public function openFor(Customer $customer, int $amount): ProductContract
    {
        return ($this->open)(new ProductRequest($customer->id, $amount, self::termOf($this->code)));
    }

    /**
     * The contracts as customers see them, a line each.
     *
     * @return list<string>
     */
    public function show(Date $today, ProductContract ...$contracts): array
    {
        return array_map(
            fn (object $v): string => implode(' | ', [$v->reference, $v->amount, $v->rate, $v->tier, $v->term, $v->status]),
            ($this->toViews)($contracts, $today),
        );
    }
}

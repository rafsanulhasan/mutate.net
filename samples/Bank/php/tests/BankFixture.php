<?php

declare(strict_types=1);

namespace Bank\Tests;

use Bank\Application\Customers\RegisterCustomer;
use Bank\Application\ProductRequest;
use Bank\Bank;
use Bank\Domain\Account;
use Bank\Domain\Customer;
use Bank\Domain\Date;
use Bank\Domain\Segment;
use Bank\Infrastructure\Options;

/** A bank for tests, over the in-memory infrastructure, with helpers. */
final readonly class BankFixture
{
    /** The time on the clock of the bank. */
    public const NOW = '2026-06-15T10:00:00Z';

    private function __construct(public Bank $bank)
    {
    }

    /** A bank with a small book of customers and products. */
    public static function create(): self
    {
        return self::empty()->seeded();
    }

    /** A bank with nothing in it. */
    public static function empty(int $latency = 0): self
    {
        return new self(new Bank(new Options($latency, new \DateTimeImmutable(self::NOW))));
    }

    /** An empty bank with a database-like delay on every repository call, for integration tests of 50 to 200 ms. */
    public static function slow(): self
    {
        return self::empty(12);
    }

    /** A bank for tests that open every product: a book, and a short delay, as against a local database. */
    public static function endToEnd(): self
    {
        return self::empty(2)->seeded();
    }

    public function newCustomer(string $country = 'NL', Segment $segment = Segment::Retail, int $monthlyIncome = 4_000_00): Customer
    {
        return $this->bank->customers->register(new RegisterCustomer(
            name: 'Customer ' . bin2hex(random_bytes(4)),
            dateOfBirth: Date::of(1985, 3, 1),
            country: $country,
            segment: $segment,
            monthlyIncome: $monthlyIncome,
        ));
    }

    /** Opens a current account for the customer and deposits an amount, if any. */
    public function newAccount(string $customerId, string $currency = 'EUR', int $deposit = 0, int $overdraft = 0): Account
    {
        $account = $this->bank->accounts->open($customerId, 'CUR', $currency, $overdraft);
        if ($deposit > 0) {
            $this->bank->accounts->deposit($account->id, $deposit, 'salary');
        }

        return $account;
    }

    /** Registers a customer and opens every product. */
    public function customerWithEveryProduct(): Customer
    {
        $customer = $this->newCustomer(monthlyIncome: 6_000_00);
        $bank = $this->bank;
        $products = [
            [$bank->savings, 2_000_00, 0],
            [$bank->checking, 2_000_00, 0],
            [$bank->termDeposit, 2_000_00, 12],
            [$bank->rewards, 2_000_00, 0],
            [$bank->mortgage, 2_000_00, 60],
            [$bank->personalLoan, 2_000_00, 36],
            [$bank->carLoan, 2_000_00, 36],
            [$bank->creditCard, 2_000_00, 36],
            [$bank->payments, 500_00, 0],
            [$bank->fraud, 500_00, 0],
            [$bank->foreignExchange, 500_00, 0],
            [$bank->compliance, 500_00, 0],
        ];
        foreach ($products as [$product, $amount, $term]) {
            $product->open(new ProductRequest($customer->id, $amount, $term));
        }

        return $customer;
    }

    private function seeded(): self
    {
        $segments = [Segment::Premier, Segment::Retail, Segment::Retail];
        foreach (range(0, 5) as $i) {
            $customer = $this->newCustomer(segment: $segments[$i % 3], monthlyIncome: 3_000_00 + $i * 500_00);
            $this->bank->savings->open(new ProductRequest($customer->id, 1_500_00 + $i * 1_000_00));
            $this->bank->payments->open(new ProductRequest($customer->id, 250_00));
        }

        return $this;
    }
}

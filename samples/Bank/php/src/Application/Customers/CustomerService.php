<?php

declare(strict_types=1);

namespace Bank\Application\Customers;

use Bank\Application\AccountRepository;
use Bank\Application\Clock;
use Bank\Application\CustomerRepository;
use Bank\Domain\BankException;
use Bank\Domain\Customer;
use Bank\Domain\RiskRating;
use Bank\Domain\Segment;
use Ramsey\Uuid\Uuid;

/** Registers customers and keeps their risk rating. */
final readonly class CustomerService
{
    public function __construct(
        private CustomerRepository $customers,
        private AccountRepository $accounts,
        private Clock $clock,
        private CustomerValidator $validator = new CustomerValidator(),
    ) {
    }

    /** Stores a new customer with an initial risk rating. */
    public function register(RegisterCustomer $request): Customer
    {
        $this->validator->ensureValid($request);
        if ($request->dateOfBirth->days > $this->clock->today()->days) {
            throw BankException::because('dob.future', 'The date of birth is in the future.');
        }

        $customer = new Customer(
            id: Uuid::uuid4()->toString(),
            name: trim($request->name),
            dateOfBirth: $request->dateOfBirth,
            country: $request->country,
            risk: self::initialRisk($request),
            segment: $request->segment,
            monthlyIncome: $request->monthlyIncome,
        );
        $this->customers->add($customer);

        return $customer;
    }

    /** Adds up points for the country, the segment and the income. */
    public static function initialRisk(RegisterCustomer $request): RiskRating
    {
        $points = match ($request->country) {
            'NL', 'BE', 'DE', 'LU' => 0,
            default => 2,
        };
        if ($request->segment === Segment::Business) {
            $points++;
        }

        if ($request->monthlyIncome === 0) {
            $points++;
        } elseif ($request->monthlyIncome > 50_000_00) {
            $points += 2;
        }

        return match ($points) {
            0 => RiskRating::Low,
            1, 2 => RiskRating::Medium,
            default => RiskRating::High,
        };
    }

    /** Raises the rating of deeply overdrawn customers and lowers that of customers in good standing. */
    public function reviewRisk(string $customerId): Customer
    {
        $customer = $this->customers->get($customerId) ?? throw BankException::notFound('customer');
        $held = $this->accounts->byCustomer($customerId);
        $overdrawn = 0;
        foreach ($held as $account) {
            if ($account->balance() < 0) {
                $overdrawn += -$account->balance();
            }
        }

        if ($overdrawn > $customer->monthlyIncome * 3 && $customer->risk->value < RiskRating::High->value) {
            $customer = $customer->withRisk(RiskRating::from($customer->risk->value + 1));
        } elseif ($overdrawn === 0 && count($held) >= 2 && $customer->risk === RiskRating::Medium) {
            $customer = $customer->withRisk(RiskRating::Low);
        }

        $this->customers->update($customer);

        return $customer;
    }
}

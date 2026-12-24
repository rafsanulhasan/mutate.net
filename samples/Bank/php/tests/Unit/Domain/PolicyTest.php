<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Domain;

use Bank\Domain\Customer;
use Bank\Domain\Date;
use Bank\Domain\Products\CarLoanPolicy;
use Bank\Domain\Products\CheckingPolicy;
use Bank\Domain\Products\CompliancePolicy;
use Bank\Domain\Products\CreditCardPolicy;
use Bank\Domain\Products\ForeignExchangePolicy;
use Bank\Domain\Products\FraudPolicy;
use Bank\Domain\Products\MortgagePolicy;
use Bank\Domain\Products\PaymentsPolicy;
use Bank\Domain\Products\PersonalLoanPolicy;
use Bank\Domain\Products\ProductPolicy;
use Bank\Domain\Products\RewardsPolicy;
use Bank\Domain\Products\SavingsPolicy;
use Bank\Domain\Products\TermDepositPolicy;
use Bank\Domain\ProductTier;
use Bank\Domain\RiskRating;
use Bank\Domain\Segment;
use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

final class PolicyTest extends TestCase
{
    #[DataProvider('customers')]
    public function testEligibility(ProductPolicy $policy, int $birthYear, string $country, RiskRating $risk, bool $expected): void
    {
        $customer = self::customer($birthYear, $country, $risk);
        self::assertSame($expected, $policy->isEligible($customer, Date::of(2026, 6, 15)));
    }

    /** @return iterable<string, array{ProductPolicy, int, string, RiskRating, bool}> */
    public static function customers(): iterable
    {
        yield 'Savings at home' => [new SavingsPolicy(), 1980, 'NL', RiskRating::Low, true];
        yield 'Savings abroad' => [new SavingsPolicy(), 1980, 'PT', RiskRating::Low, false];
        yield 'Savings prohibited' => [new SavingsPolicy(), 1980, 'NL', RiskRating::Prohibited, false];
        yield 'Savings too young' => [new SavingsPolicy(), 2009, 'NL', RiskRating::Low, false];

        yield 'Checking at home' => [new CheckingPolicy(), 1980, 'NL', RiskRating::Low, true];
        yield 'Checking abroad' => [new CheckingPolicy(), 1980, 'PT', RiskRating::Low, false];
        yield 'Checking prohibited' => [new CheckingPolicy(), 1980, 'NL', RiskRating::Prohibited, false];
        yield 'Checking too young' => [new CheckingPolicy(), 2011, 'NL', RiskRating::Low, false];

        yield 'Term Deposit at home' => [new TermDepositPolicy(), 1980, 'NL', RiskRating::Low, true];
        yield 'Term Deposit abroad' => [new TermDepositPolicy(), 1980, 'PT', RiskRating::Low, false];
        yield 'Term Deposit prohibited' => [new TermDepositPolicy(), 1980, 'NL', RiskRating::Prohibited, false];
        yield 'Term Deposit too young' => [new TermDepositPolicy(), 2009, 'NL', RiskRating::Low, false];

        yield 'Rewards at home' => [new RewardsPolicy(), 1980, 'NL', RiskRating::Low, true];
        yield 'Rewards abroad' => [new RewardsPolicy(), 1980, 'PT', RiskRating::Low, false];
        yield 'Rewards prohibited' => [new RewardsPolicy(), 1980, 'NL', RiskRating::Prohibited, false];
        yield 'Rewards too young' => [new RewardsPolicy(), 2009, 'NL', RiskRating::Low, false];

        yield 'Mortgage at home' => [new MortgagePolicy(), 1980, 'NL', RiskRating::Low, true];
        yield 'Mortgage abroad' => [new MortgagePolicy(), 1980, 'PT', RiskRating::Low, false];
        yield 'Mortgage prohibited' => [new MortgagePolicy(), 1980, 'NL', RiskRating::Prohibited, false];
        yield 'Mortgage too young' => [new MortgagePolicy(), 2006, 'NL', RiskRating::Low, false];

        yield 'Personal Loan at home' => [new PersonalLoanPolicy(), 1980, 'NL', RiskRating::Low, true];
        yield 'Personal Loan abroad' => [new PersonalLoanPolicy(), 1980, 'PT', RiskRating::Low, false];
        yield 'Personal Loan prohibited' => [new PersonalLoanPolicy(), 1980, 'NL', RiskRating::Prohibited, false];
        yield 'Personal Loan too young' => [new PersonalLoanPolicy(), 2009, 'NL', RiskRating::Low, false];

        yield 'Car Loan at home' => [new CarLoanPolicy(), 1980, 'NL', RiskRating::Low, true];
        yield 'Car Loan abroad' => [new CarLoanPolicy(), 1980, 'PT', RiskRating::Low, false];
        yield 'Car Loan prohibited' => [new CarLoanPolicy(), 1980, 'NL', RiskRating::Prohibited, false];
        yield 'Car Loan too young' => [new CarLoanPolicy(), 2009, 'NL', RiskRating::Low, false];

        yield 'Credit Card at home' => [new CreditCardPolicy(), 1980, 'NL', RiskRating::Low, true];
        yield 'Credit Card abroad' => [new CreditCardPolicy(), 1980, 'PT', RiskRating::Low, false];
        yield 'Credit Card prohibited' => [new CreditCardPolicy(), 1980, 'NL', RiskRating::Prohibited, false];
        yield 'Credit Card too young' => [new CreditCardPolicy(), 2009, 'NL', RiskRating::Low, false];

        yield 'Payments at home' => [new PaymentsPolicy(), 1980, 'NL', RiskRating::Low, true];
        yield 'Payments abroad' => [new PaymentsPolicy(), 1980, 'PT', RiskRating::Low, false];
        yield 'Payments prohibited' => [new PaymentsPolicy(), 1980, 'NL', RiskRating::Prohibited, false];
        yield 'Payments too young' => [new PaymentsPolicy(), 2011, 'NL', RiskRating::Low, false];

        yield 'Fraud at home' => [new FraudPolicy(), 1980, 'NL', RiskRating::Low, true];
        yield 'Fraud abroad' => [new FraudPolicy(), 1980, 'PT', RiskRating::Low, false];
        yield 'Fraud prohibited' => [new FraudPolicy(), 1980, 'NL', RiskRating::Prohibited, false];

        yield 'Foreign Exchange at home' => [new ForeignExchangePolicy(), 1980, 'NL', RiskRating::Low, true];
        yield 'Foreign Exchange abroad' => [new ForeignExchangePolicy(), 1980, 'PT', RiskRating::Low, false];
        yield 'Foreign Exchange prohibited' => [new ForeignExchangePolicy(), 1980, 'NL', RiskRating::Prohibited, false];
        yield 'Foreign Exchange too young' => [new ForeignExchangePolicy(), 2009, 'NL', RiskRating::Low, false];

        yield 'Compliance at home' => [new CompliancePolicy(), 1980, 'NL', RiskRating::Low, true];
        yield 'Compliance abroad' => [new CompliancePolicy(), 1980, 'PT', RiskRating::Low, false];
        yield 'Compliance prohibited' => [new CompliancePolicy(), 1980, 'NL', RiskRating::Prohibited, false];
    }

    #[DataProvider('amounts')]
    public function testTiers(ProductPolicy $policy, Segment $segment, int $amount, ProductTier $expected): void
    {
        self::assertSame($expected, $policy->tierFor(self::customer(segment: $segment), $amount));
    }

    /** @return iterable<string, array{ProductPolicy, Segment, int, ProductTier}> */
    public static function amounts(): iterable
    {
        yield 'Savings premier' => [new SavingsPolicy(), Segment::Premier, 10_000_00, ProductTier::Gold];
        yield 'Savings business' => [new SavingsPolicy(), Segment::Business, 10_000_00, ProductTier::Silver];
        yield 'Savings retail' => [new SavingsPolicy(), Segment::Retail, 2_500_00, ProductTier::Silver];
        yield 'Savings small' => [new SavingsPolicy(), Segment::Retail, 2_499_00, ProductTier::Bronze];

        yield 'Checking premier' => [new CheckingPolicy(), Segment::Premier, 20_000_00, ProductTier::Gold];
        yield 'Checking business' => [new CheckingPolicy(), Segment::Business, 20_000_00, ProductTier::Silver];
        yield 'Checking retail' => [new CheckingPolicy(), Segment::Retail, 5_000_00, ProductTier::Silver];
        yield 'Checking small' => [new CheckingPolicy(), Segment::Retail, 4_999_00, ProductTier::Bronze];

        yield 'Term Deposit premier' => [new TermDepositPolicy(), Segment::Premier, 30_000_00, ProductTier::Gold];
        yield 'Term Deposit business' => [new TermDepositPolicy(), Segment::Business, 30_000_00, ProductTier::Silver];
        yield 'Term Deposit retail' => [new TermDepositPolicy(), Segment::Retail, 7_500_00, ProductTier::Silver];
        yield 'Term Deposit small' => [new TermDepositPolicy(), Segment::Retail, 7_499_00, ProductTier::Bronze];

        yield 'Rewards premier' => [new RewardsPolicy(), Segment::Premier, 40_000_00, ProductTier::Gold];
        yield 'Rewards business' => [new RewardsPolicy(), Segment::Business, 40_000_00, ProductTier::Silver];
        yield 'Rewards retail' => [new RewardsPolicy(), Segment::Retail, 10_000_00, ProductTier::Silver];
        yield 'Rewards small' => [new RewardsPolicy(), Segment::Retail, 9_999_00, ProductTier::Bronze];

        yield 'Mortgage premier' => [new MortgagePolicy(), Segment::Premier, 10_000_00, ProductTier::Gold];
        yield 'Mortgage business' => [new MortgagePolicy(), Segment::Business, 10_000_00, ProductTier::Silver];
        yield 'Mortgage retail' => [new MortgagePolicy(), Segment::Retail, 2_500_00, ProductTier::Silver];
        yield 'Mortgage small' => [new MortgagePolicy(), Segment::Retail, 2_499_00, ProductTier::Bronze];

        yield 'Personal Loan premier' => [new PersonalLoanPolicy(), Segment::Premier, 20_000_00, ProductTier::Gold];
        yield 'Personal Loan business' => [new PersonalLoanPolicy(), Segment::Business, 20_000_00, ProductTier::Silver];
        yield 'Personal Loan retail' => [new PersonalLoanPolicy(), Segment::Retail, 5_000_00, ProductTier::Silver];
        yield 'Personal Loan small' => [new PersonalLoanPolicy(), Segment::Retail, 4_999_00, ProductTier::Bronze];

        yield 'Car Loan premier' => [new CarLoanPolicy(), Segment::Premier, 30_000_00, ProductTier::Gold];
        yield 'Car Loan business' => [new CarLoanPolicy(), Segment::Business, 30_000_00, ProductTier::Silver];
        yield 'Car Loan retail' => [new CarLoanPolicy(), Segment::Retail, 7_500_00, ProductTier::Silver];
        yield 'Car Loan small' => [new CarLoanPolicy(), Segment::Retail, 7_499_00, ProductTier::Bronze];

        yield 'Credit Card premier' => [new CreditCardPolicy(), Segment::Premier, 40_000_00, ProductTier::Gold];
        yield 'Credit Card business' => [new CreditCardPolicy(), Segment::Business, 40_000_00, ProductTier::Silver];
        yield 'Credit Card retail' => [new CreditCardPolicy(), Segment::Retail, 10_000_00, ProductTier::Silver];
        yield 'Credit Card small' => [new CreditCardPolicy(), Segment::Retail, 9_999_00, ProductTier::Bronze];

        yield 'Payments premier' => [new PaymentsPolicy(), Segment::Premier, 10_000_00, ProductTier::Gold];
        yield 'Payments business' => [new PaymentsPolicy(), Segment::Business, 10_000_00, ProductTier::Silver];
        yield 'Payments retail' => [new PaymentsPolicy(), Segment::Retail, 2_500_00, ProductTier::Silver];
        yield 'Payments small' => [new PaymentsPolicy(), Segment::Retail, 2_499_00, ProductTier::Bronze];

        yield 'Fraud premier' => [new FraudPolicy(), Segment::Premier, 20_000_00, ProductTier::Gold];
        yield 'Fraud business' => [new FraudPolicy(), Segment::Business, 20_000_00, ProductTier::Silver];
        yield 'Fraud retail' => [new FraudPolicy(), Segment::Retail, 5_000_00, ProductTier::Silver];
        yield 'Fraud small' => [new FraudPolicy(), Segment::Retail, 4_999_00, ProductTier::Bronze];

        yield 'Foreign Exchange premier' => [new ForeignExchangePolicy(), Segment::Premier, 30_000_00, ProductTier::Gold];
        yield 'Foreign Exchange business' => [new ForeignExchangePolicy(), Segment::Business, 30_000_00, ProductTier::Silver];
        yield 'Foreign Exchange retail' => [new ForeignExchangePolicy(), Segment::Retail, 7_500_00, ProductTier::Silver];
        yield 'Foreign Exchange small' => [new ForeignExchangePolicy(), Segment::Retail, 7_499_00, ProductTier::Bronze];

        yield 'Compliance premier' => [new CompliancePolicy(), Segment::Premier, 40_000_00, ProductTier::Gold];
        yield 'Compliance business' => [new CompliancePolicy(), Segment::Business, 40_000_00, ProductTier::Silver];
        yield 'Compliance retail' => [new CompliancePolicy(), Segment::Retail, 10_000_00, ProductTier::Silver];
        yield 'Compliance small' => [new CompliancePolicy(), Segment::Retail, 9_999_00, ProductTier::Bronze];
    }

    private static function customer(int $birthYear = 1980, string $country = 'NL', RiskRating $risk = RiskRating::Low, Segment $segment = Segment::Retail): Customer
    {
        return new Customer(Uuid::uuid4()->toString(), 'P', Date::of($birthYear, 1, 1), $country, $risk, $segment, 3_000_00);
    }
}

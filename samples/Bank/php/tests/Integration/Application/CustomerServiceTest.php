<?php

declare(strict_types=1);

namespace Bank\Tests\Integration\Application;

use Bank\Application\Customers\CustomerService;
use Bank\Application\Customers\RegisterCustomer;
use Bank\Domain\Date;
use Bank\Domain\RiskRating;
use Bank\Domain\Segment;
use Bank\Tests\AssertsRefusals;
use Bank\Tests\BankFixture;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

final class CustomerServiceTest extends TestCase
{
    use AssertsRefusals;

    #[TestWith(['NL', Segment::Retail, 4_000_00, RiskRating::Low])]
    #[TestWith(['NL', Segment::Business, 4_000_00, RiskRating::Medium])]
    #[TestWith(['PT', Segment::Retail, 4_000_00, RiskRating::Medium])]
    #[TestWith(['PT', Segment::Business, 0, RiskRating::High])]
    #[TestWith(['DE', Segment::Retail, 60_000_00, RiskRating::Medium])]
    #[TestWith(['LU', Segment::Premier, 0, RiskRating::Medium])]
    public function testInitialRiskAddsUpPoints(string $country, Segment $segment, int $income, RiskRating $expected): void
    {
        self::assertSame($expected, CustomerService::initialRisk(new RegisterCustomer('A', Date::of(1980, 1, 1), $country, $segment, $income)));
    }

    #[TestWith(['', 'NL', 'name.required'])]
    #[TestWith(['Ann', 'nl', 'country.format'])]
    #[TestWith(['Ann', 'XX', 'country.sanctioned'])]
    public function testInvalidRegistrationsAreRefused(string $name, string $country, string $code): void
    {
        $customers = BankFixture::create()->bank->customers;
        self::assertRefused($code, fn () => $customers->register(self::registration($name, $country)));
    }

    public function testABirthDateInTheFutureIsRefused(): void
    {
        $customers = BankFixture::create()->bank->customers;
        self::assertRefused('dob.future', fn () => $customers->register(self::registration('Ann', birthYear: 2027)));
    }

    public function testRegistrationTrimsTheNameAndStoresTheCustomer(): void
    {
        $bank = BankFixture::create()->bank;
        $customer = $bank->customers->register(self::registration('  Ann Smit '));
        self::assertSame('Ann Smit', $customer->name);
        self::assertNotNull($bank->customerRepository->get($customer->id));
    }

    public function testRiskReviewRaisesTheRatingOfDeeplyOverdrawnCustomers(): void
    {
        $fixture = BankFixture::create();
        $customer = $fixture->newCustomer(monthlyIncome: 100_00);
        $account = $fixture->newAccount($customer->id, overdraft: 1_000_00);
        $fixture->bank->accounts->withdraw($account->id, 400_00, 'x');
        self::assertSame(RiskRating::Medium, $fixture->bank->customers->reviewRisk($customer->id)->risk);
    }

    public function testRiskReviewLowersMediumCustomersInGoodStanding(): void
    {
        $fixture = BankFixture::create();
        $customer = $fixture->newCustomer(segment: Segment::Business);
        self::assertSame(RiskRating::Medium, $customer->risk);
        foreach (['CUR', 'SAV'] as $product) {
            $fixture->bank->accounts->open($customer->id, $product, 'EUR');
        }

        self::assertSame(RiskRating::Low, $fixture->bank->customers->reviewRisk($customer->id)->risk);
        self::assertRefused('customer.notFound', fn () => $fixture->bank->customers->reviewRisk(Uuid::uuid4()->toString()));
    }

    private static function registration(string $name, string $country = 'NL', int $birthYear = 1990): RegisterCustomer
    {
        return new RegisterCustomer($name, Date::of($birthYear, 1, 1), $country, Segment::Retail, 1_000_00);
    }
}

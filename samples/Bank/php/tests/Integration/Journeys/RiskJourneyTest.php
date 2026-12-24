<?php

declare(strict_types=1);

namespace Bank\Tests\Integration\Journeys;

use Bank\Application\ProductRequest;
use Bank\Tests\AssertsRefusals;
use Bank\Tests\BankFixture;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

/** What the scoring products and the lenders refuse once they know the customer. */
final class RiskJourneyTest extends TestCase
{
    use AssertsRefusals;

    #[TestWith(['PAY8', 10_001_00])]
    #[TestWith(['FRA5', 5_001_00])]
    #[TestWith(['FOR15', 20_001_00])]
    #[TestWith(['COM10', 15_001_00])]
    public function testALargeAmountFromANewCustomerAbroadIsBlocked(string $code, int $amount): void
    {
        $fixture = BankFixture::empty();
        $customer = $fixture->newCustomer('BE');
        $refusal = self::assertRefused('risk.blocked', fn () => Product::of($code, $fixture->bank)->openFor($customer, $amount));
        self::assertSame('Blocked with a score of 80.', $refusal->getMessage());
    }

    #[TestWith(['PAY8', 2_501_00])]
    #[TestWith(['FRA5', 1_001_00])]
    #[TestWith(['COM10', 3_001_00])]
    public function testAMediumAmountFromANewCustomerIsReviewed(string $code, int $amount): void
    {
        $fixture = BankFixture::empty();
        $customer = $fixture->newCustomer();
        self::assertRefused('review.required', fn () => Product::of($code, $fixture->bank)->openFor($customer, $amount));
    }

    public function testForeignExchangeAllowsAMediumAmountFromANewCustomer(): void
    {
        $fixture = BankFixture::empty();
        $contract = Product::of('FOR15', $fixture->bank)->openFor($fixture->newCustomer(), 5_001_00);
        self::assertSame(5_001_00, $contract->amount);
    }

    #[TestWith(['MOR8', 60, 'A payment of 217.76 is too high for the income.'])]
    #[TestWith(['PER12', 60, 'A payment of 234.23 is too high for the income.'])]
    #[TestWith(['CAR7', 60, 'A payment of 229.21 is too high for the income.'])]
    #[TestWith(['CRE10', 36, 'A payment of 415.40 is too high for the income.'])]
    public function testALoanMustFitTheIncome(string $code, int $term, string $expected): void
    {
        $fixture = BankFixture::empty();
        $request = new ProductRequest($fixture->newCustomer(monthlyIncome: 400_00)->id, 12_000_00, $term);
        $refusal = self::assertRefused('loan.unaffordable', fn () => (Product::of($code, $fixture->bank)->open)($request));
        self::assertSame($expected, $refusal->getMessage());
    }
}

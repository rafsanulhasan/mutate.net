<?php

declare(strict_types=1);

namespace Bank\Tests\Integration\Application;

use Bank\Application\ProductRequest;
use Bank\Domain\Date;
use Bank\Domain\ProductTier;
use Bank\Infrastructure\Notification;
use Bank\Tests\AssertsRefusals;
use Bank\Tests\BankFixture;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

final class ComplianceServiceTest extends TestCase
{
    use AssertsRefusals;

    public function testQuoteForAnEligibleCustomerSucceeds(): void
    {
        $fixture = BankFixture::create();
        $quote = $fixture->bank->compliance->quote(self::request($fixture->newCustomer()->id));
        self::assertSame(500_00, $quote->amount);
        self::assertSame(ProductTier::Bronze, $quote->tier);
        self::assertFalse($quote->manualReview);
        self::assertSame(250_000, $quote->rate);
        self::assertSame(50, $quote->monthlyAmount);
    }

    public function testQuoteForAnUnknownCustomerFails(): void
    {
        $bank = BankFixture::create()->bank;
        self::assertRefused('customer.notFound', fn () => $bank->compliance->quote(self::request(Uuid::uuid4()->toString())));
    }

    public function testQuoteForACustomerOutsideTheMarketsIsRefused(): void
    {
        $fixture = BankFixture::create();
        $customer = $fixture->newCustomer(country: 'PT');
        self::assertRefused('customer.notEligible', fn () => $fixture->bank->compliance->quote(self::request($customer->id)));
    }

    public function testAnInvalidRequestIsRefusedBeforeTheCustomerIsLookedUp(): void
    {
        $bank = BankFixture::create()->bank;
        $refusal = self::assertRefused('amount.positive', fn () => $bank->compliance->quote(self::request(Uuid::uuid4()->toString(), 0)));
        self::assertFalse($refusal->hasCode('customer.notFound'));
    }

    public function testOpenBooksTheContractAndNotifies(): void
    {
        $fixture = BankFixture::create();
        $bank = $fixture->bank;
        $customer = $fixture->newCustomer();
        $contract = $bank->compliance->open(self::request($customer->id));
        self::assertSame('COM10', $contract->product);
        self::assertEquals(Date::of(2026, 6, 15), $contract->startsOn);
        self::assertSame(499_50, $bank->accountRepository->get($contract->accountId)?->balance());

        $opened = array_filter(
            $bank->notifications->sent(),
            fn (Notification $n): bool => $n->customerId === $customer->id && $n->template === 'COM10.opened',
        );
        self::assertCount(1, $opened);
        self::assertCount(1, $bank->contracts['COM10']->byCustomer($customer->id));
    }

    public function testMonthEndBooksChargesForOpenContracts(): void
    {
        $fixture = BankFixture::slow();
        $fixture->bank->compliance->open(self::request($fixture->newCustomer()->id));
        $result = $fixture->bank->compliance->applyMonthEnd(Date::of(2026, 6, 30));
        self::assertSame(1, $result->contracts);
        self::assertSame(0, $result->credited);
        self::assertSame(0, $result->charged);
    }

    private static function request(string $customerId, int $amount = 500_00): ProductRequest
    {
        return new ProductRequest($customerId, $amount, 0);
    }
}

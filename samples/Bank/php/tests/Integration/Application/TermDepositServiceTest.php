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

final class TermDepositServiceTest extends TestCase
{
    use AssertsRefusals;

    public function testQuoteForAnEligibleCustomerSucceeds(): void
    {
        $fixture = BankFixture::create();
        $quote = $fixture->bank->termDeposit->quote(self::request($fixture->newCustomer()->id));
        self::assertSame(2_000_00, $quote->amount);
        self::assertSame(ProductTier::Bronze, $quote->tier);
        self::assertFalse($quote->manualReview);
        self::assertSame(25_000, $quote->rate);
        self::assertSame(4_17, $quote->monthlyAmount);
    }

    public function testQuoteForAnUnknownCustomerFails(): void
    {
        $bank = BankFixture::create()->bank;
        self::assertRefused('customer.notFound', fn () => $bank->termDeposit->quote(self::request(Uuid::uuid4()->toString())));
    }

    public function testQuoteForACustomerOutsideTheMarketsIsRefused(): void
    {
        $fixture = BankFixture::create();
        $customer = $fixture->newCustomer(country: 'PT');
        self::assertRefused('customer.notEligible', fn () => $fixture->bank->termDeposit->quote(self::request($customer->id)));
    }

    public function testAnInvalidRequestIsRefusedBeforeTheCustomerIsLookedUp(): void
    {
        $bank = BankFixture::create()->bank;
        $refusal = self::assertRefused('amount.positive', fn () => $bank->termDeposit->quote(self::request(Uuid::uuid4()->toString(), 0)));
        self::assertFalse($refusal->hasCode('customer.notFound'));
    }

    public function testOpenBooksTheContractAndNotifies(): void
    {
        $fixture = BankFixture::create();
        $bank = $fixture->bank;
        $customer = $fixture->newCustomer();
        $contract = $bank->termDeposit->open(self::request($customer->id));
        self::assertSame('TER11', $contract->product);
        self::assertEquals(Date::of(2026, 6, 15), $contract->startsOn);
        self::assertSame(2_000_00, $bank->accountRepository->get($contract->accountId)?->balance());

        $opened = array_filter(
            $bank->notifications->sent(),
            fn (Notification $n): bool => $n->customerId === $customer->id && $n->template === 'TER11.opened',
        );
        self::assertCount(1, $opened);
        self::assertCount(1, $bank->contracts['TER11']->byCustomer($customer->id));
    }

    public function testMonthEndBooksInterestAndFeesForOpenContracts(): void
    {
        $fixture = BankFixture::slow();
        $fixture->bank->termDeposit->open(self::request($fixture->newCustomer()->id));
        $result = $fixture->bank->termDeposit->applyMonthEnd(Date::of(2026, 6, 30));
        self::assertSame(1, $result->contracts);
        self::assertSame(4_17, $result->credited);
        self::assertSame(0, $result->charged);
    }

    private static function request(string $customerId, int $amount = 2_000_00): ProductRequest
    {
        return new ProductRequest($customerId, $amount, 12);
    }
}

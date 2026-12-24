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

final class CreditCardServiceTest extends TestCase
{
    use AssertsRefusals;

    public function testQuoteForAnEligibleCustomerSucceeds(): void
    {
        $fixture = BankFixture::create();
        $quote = $fixture->bank->creditCard->quote(self::request($fixture->newCustomer()->id));
        self::assertSame(2_000_00, $quote->amount);
        self::assertSame(ProductTier::Bronze, $quote->tier);
        self::assertFalse($quote->manualReview);
        self::assertSame(154_000, $quote->rate);
        self::assertEqualsWithDelta(69_72, $quote->monthlyAmount, 2);
    }

    public function testQuoteForAnUnknownCustomerFails(): void
    {
        $bank = BankFixture::create()->bank;
        self::assertRefused('customer.notFound', fn () => $bank->creditCard->quote(self::request(Uuid::uuid4()->toString())));
    }

    public function testQuoteForACustomerOutsideTheMarketsIsRefused(): void
    {
        $fixture = BankFixture::create();
        $customer = $fixture->newCustomer(country: 'PT');
        self::assertRefused('customer.notEligible', fn () => $fixture->bank->creditCard->quote(self::request($customer->id)));
    }

    public function testAnInvalidRequestIsRefusedBeforeTheCustomerIsLookedUp(): void
    {
        $bank = BankFixture::create()->bank;
        $refusal = self::assertRefused('amount.positive', fn () => $bank->creditCard->quote(self::request(Uuid::uuid4()->toString(), 0)));
        self::assertFalse($refusal->hasCode('customer.notFound'));
    }

    public function testOpenBooksTheContractAndNotifies(): void
    {
        $fixture = BankFixture::create();
        $bank = $fixture->bank;
        $customer = $fixture->newCustomer();
        $contract = $bank->creditCard->open(self::request($customer->id));
        self::assertSame('CRE10', $contract->product);
        self::assertEquals(Date::of(2026, 6, 15), $contract->startsOn);
        self::assertSame(-2_000_00, $bank->accountRepository->get($contract->accountId)?->balance());

        $opened = array_filter(
            $bank->notifications->sent(),
            fn (Notification $n): bool => $n->customerId === $customer->id && $n->template === 'CRE10.opened',
        );
        self::assertCount(1, $opened);
        self::assertCount(1, $bank->contracts['CRE10']->byCustomer($customer->id));
    }

    public function testMonthEndBooksInstalmentsAndInterestForOpenContracts(): void
    {
        $fixture = BankFixture::slow();
        $fixture->bank->creditCard->open(self::request($fixture->newCustomer()->id));
        $result = $fixture->bank->creditCard->applyMonthEnd(Date::of(2026, 6, 30));
        self::assertSame(1, $result->contracts);
        self::assertEqualsWithDelta(69_72, $result->credited, 2);
        self::assertGreaterThan(0, $result->charged);
    }

    private static function request(string $customerId, int $amount = 2_000_00): ProductRequest
    {
        return new ProductRequest($customerId, $amount, 36);
    }
}

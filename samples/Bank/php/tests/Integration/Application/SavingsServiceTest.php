<?php

declare(strict_types=1);

namespace Bank\Tests\Integration\Application;

use Bank\Application\ProductRequest;
use Bank\Domain\Date;
use Bank\Domain\ProductTier;
use Bank\Infrastructure\Notification;
use Bank\Tests\AssertsRefusals;
use Bank\Tests\BankFixture;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

final class SavingsServiceTest extends TestCase
{
    use AssertsRefusals;

    public function testQuoteForAnEligibleCustomerSucceeds(): void
    {
        $fixture = BankFixture::create();
        $quote = $fixture->bank->savings->quote(self::request($fixture->newCustomer()->id));
        self::assertSame(2_000_00, $quote->amount);
        self::assertSame(ProductTier::Bronze, $quote->tier);
        self::assertFalse($quote->manualReview);
        self::assertSame(15_000, $quote->rate);
        self::assertSame(2_50, $quote->monthlyAmount);
    }

    public function testQuoteForAnUnknownCustomerFails(): void
    {
        $bank = BankFixture::create()->bank;
        self::assertRefused('customer.notFound', fn () => $bank->savings->quote(self::request(Uuid::uuid4()->toString())));
    }

    public function testQuoteForACustomerOutsideTheMarketsIsRefused(): void
    {
        $fixture = BankFixture::create();
        $customer = $fixture->newCustomer(country: 'PT');
        self::assertRefused('customer.notEligible', fn () => $fixture->bank->savings->quote(self::request($customer->id)));
    }

    public function testAnInvalidRequestIsRefusedBeforeTheCustomerIsLookedUp(): void
    {
        $bank = BankFixture::create()->bank;
        $refusal = self::assertRefused('amount.positive', fn () => $bank->savings->quote(self::request(Uuid::uuid4()->toString(), 0)));
        self::assertFalse($refusal->hasCode('customer.notFound'));
    }

    public function testOpenBooksTheContractAndNotifies(): void
    {
        $fixture = BankFixture::create();
        $bank = $fixture->bank;
        $customer = $fixture->newCustomer();
        $contract = $bank->savings->open(self::request($customer->id));
        self::assertSame('SAV7', $contract->product);
        self::assertEquals(Date::of(2026, 6, 15), $contract->startsOn);
        self::assertSame(2_000_00, $bank->accountRepository->get($contract->accountId)?->balance());

        $opened = array_filter(
            $bank->notifications->sent(),
            fn (Notification $n): bool => $n->customerId === $customer->id && $n->template === 'SAV7.opened',
        );
        self::assertCount(1, $opened);
        self::assertCount(1, $bank->contracts['SAV7']->byCustomer($customer->id));
    }

    public function testMonthEndBooksInterestAndFeesForOpenContracts(): void
    {
        $fixture = BankFixture::slow();
        $fixture->bank->savings->open(self::request($fixture->newCustomer()->id));
        $result = $fixture->bank->savings->applyMonthEnd(Date::of(2026, 6, 30));
        self::assertSame(1, $result->contracts);
        self::assertSame(2_50, $result->credited);
        self::assertSame(0, $result->charged);
    }

    #[TestWith([1_999_00, 1_00])]
    #[TestWith([2_000_00, 0])]
    public function testAFeeTakesNoMoreThanIsAvailable(int $withdrawn, int $booked): void
    {
        $fixture = BankFixture::slow();
        $bank = $fixture->bank;
        $contract = $bank->savings->open(self::request($fixture->newCustomer()->id));
        $bank->accounts->withdraw($contract->accountId, $withdrawn, 'cash');
        $result = $bank->savings->applyMonthEnd(Date::of(2026, 6, 30));

        $ledger = 0;
        foreach ($bank->ledger->forAccount($contract->accountId) as $entry) {
            $ledger += $entry->signedAmount();
        }

        self::assertSame(0, $bank->accountRepository->get($contract->accountId)?->balance());
        self::assertSame(0, $ledger);
        self::assertSame($booked, $result->charged);
    }

    private static function request(string $customerId, int $amount = 2_000_00): ProductRequest
    {
        return new ProductRequest($customerId, $amount, 0);
    }
}

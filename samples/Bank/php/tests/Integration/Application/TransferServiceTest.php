<?php

declare(strict_types=1);

namespace Bank\Tests\Integration\Application;

use Bank\Application\Transfers\TransferReceipt;
use Bank\Application\Transfers\TransferRequest;
use Bank\Application\Transfers\TransferService;
use Bank\Domain\BankException;
use Bank\Domain\Rate;
use Bank\Tests\AssertsRefusals;
use Bank\Tests\BankFixture;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

final class TransferServiceTest extends TestCase
{
    use AssertsRefusals;

    private BankFixture $fixture;

    private TransferService $transfers;

    protected function setUp(): void
    {
        $this->fixture = BankFixture::create();
        $this->transfers = $this->fixture->bank->transfers;
    }

    public function testATransferMovesTheAmount(): void
    {
        [$from, $to] = $this->openPair(1_000_00);
        $receipt = $this->transfers->transfer(new TransferRequest($from->id, $to->id, 300_00, 'rent'));
        self::assertSame(700_00, $from->balance());
        self::assertSame(300_00, $to->balance());
        self::assertSame(0, $receipt->fee);
        self::assertSame(Rate::SCALE, $receipt->rate);
    }

    public function testInstantTransfersCostAFee(): void
    {
        [$from, $to] = $this->openPair(1_000_00);
        $receipt = $this->transfers->transfer(new TransferRequest($from->id, $to->id, 100_00, 'now', instant: true));
        self::assertSame(50, $receipt->fee);
        self::assertSame(899_50, $from->balance());
    }

    #[TestWith(['EUR', 'USD', 1_000_00, 1_086_96, 2_50])]
    #[TestWith(['GBP', 'EUR', 200_00, 234_00, 2_00])]
    #[TestWith(['EUR', 'JPY', 100_00, 16_393_00, 2_00])]
    public function testCrossCurrencyTransfersConvertAndCharge(string $fromCurrency, string $toCurrency, int $amount, int $credited, int $fee): void
    {
        [$from, $to] = $this->openPair(5_000_00, $fromCurrency, $toCurrency);
        $receipt = $this->transfers->transfer(new TransferRequest($from->id, $to->id, $amount, 'fx'));
        self::assertSame($credited, $to->balance());
        self::assertSame($fee, $receipt->fee);
    }

    #[TestWith([''])]
    #[TestWith(['   '])]
    public function testAReferenceIsRequired(string $reference): void
    {
        [$from, $to] = $this->openPair(0);
        self::assertRefused('reference.invalid', fn () => $this->transfers->transfer(new TransferRequest($from->id, $to->id, 1_00, $reference)));
    }

    public function testSameAccountUnknownAccountAndInsufficientFundsAreRefused(): void
    {
        [$from, $to] = $this->openPair(50_00);
        $transfer = fn (string $toId, int $amount): \Closure => fn () => $this->transfers->transfer(new TransferRequest($from->id, $toId, $amount, 'x'));
        self::assertRefused('transfer.sameAccount', $transfer($from->id, 1_00));
        self::assertRefused('account.notFound', $transfer(Uuid::uuid4()->toString(), 1_00));
        self::assertRefused('funds.insufficient', $transfer($to->id, 50_01));
        self::assertRefused('amount.positive', $transfer($to->id, 0));
    }

    public function testAnAmountThatConvertsToNothingIsRefused(): void
    {
        [$from, $to] = $this->openPair(100_00, 'JPY');
        self::assertRefused('amount.tooSmall', fn () => $this->transfers->transfer(new TransferRequest($from->id, $to->id, 50, 'fx')));
        self::assertSame(100_00, $from->balance());
    }

    public function testLargeTransfersOfHighRiskCustomersNeedReview(): void
    {
        $customer = $this->fixture->newCustomer('PT', monthlyIncome: 0);
        $from = $this->fixture->newAccount($customer->id, deposit: 20_000_00);
        $to = $this->fixture->newAccount($customer->id);
        self::assertRefused('transfer.review', fn () => $this->transfers->transfer(new TransferRequest($from->id, $to->id, 15_000_00, 'big')));
        $receipt = $this->transfers->transfer(new TransferRequest($from->id, $to->id, 14_999_00, 'big'));
        self::assertSame(14_999_00, $receipt->credited);
    }

    public function testABatchRunsInstantTransfersFirstAndSmallestFirst(): void
    {
        [$from, $to] = $this->openPair(100_00);
        $outcomes = $this->transfers->batch([
            new TransferRequest($from->id, $to->id, 60_00, 'a'),
            new TransferRequest($from->id, $to->id, 30_00, 'b', instant: true),
            new TransferRequest($from->id, $to->id, 50_00, 'c'),
        ]);
        self::assertSame(
            [TransferReceipt::class, TransferReceipt::class, BankException::class],
            array_map(fn (object $outcome): string => $outcome::class, $outcomes),
        );
        self::assertSame(19_50, $from->balance());
    }

    /**
     * Two more accounts of one customer, the first one funded.
     *
     * @return array{\Bank\Domain\Account, \Bank\Domain\Account}
     */
    private function openPair(int $balance, string $fromCurrency = 'EUR', string $toCurrency = 'EUR'): array
    {
        $customer = $this->fixture->newCustomer();

        return [$this->fixture->newAccount($customer->id, $fromCurrency, $balance), $this->fixture->newAccount($customer->id, $toCurrency)];
    }
}

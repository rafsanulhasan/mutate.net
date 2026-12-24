<?php

declare(strict_types=1);

namespace Bank\Tests\Integration\Application;

use Bank\Domain\Account;
use Bank\Domain\AccountStatus;
use Bank\Domain\RiskRating;
use Bank\Domain\Segment;
use Bank\Tests\AssertsRefusals;
use Bank\Tests\BankFixture;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

final class AccountServiceTest extends TestCase
{
    use AssertsRefusals;

    private BankFixture $fixture;

    protected function setUp(): void
    {
        $this->fixture = BankFixture::create();
    }

    public function testOpenRefusesUnknownCustomersAndCurrencies(): void
    {
        $accounts = $this->fixture->bank->accounts;
        $customer = $this->fixture->newCustomer();
        self::assertRefused('customer.notFound', fn () => $accounts->open(Uuid::uuid4()->toString(), 'CUR', 'EUR'));
        self::assertRefused('currency.unsupported', fn () => $accounts->open($customer->id, 'CUR', 'XYZ'));
    }

    public function testHighRiskCustomersGetNoOverdraft(): void
    {
        $customer = $this->fixture->newCustomer('PT', Segment::Business, 0);
        self::assertSame(RiskRating::High, $customer->risk);
        self::assertRefused('overdraft.notAllowed', fn () => $this->fixture->bank->accounts->open($customer->id, 'CUR', 'EUR', 500_00));
    }

    public function testACustomerHoldsAtMostTenOpenAccounts(): void
    {
        $customer = $this->fixture->newCustomer();
        for ($i = 0; $i < 10; $i++) {
            $this->fixture->newAccount($customer->id);
        }

        self::assertRefused('account.tooMany', fn () => $this->fixture->newAccount($customer->id));
    }

    public function testDepositAndWithdrawMoveTheBalance(): void
    {
        $account = $this->open(1_000_00);
        self::assertSame(750_00, $this->fixture->bank->accounts->withdraw($account->id, 250_00, 'rent'));
        self::assertSame(750_00, $account->balance());
    }

    #[TestWith([0])]
    #[TestWith([-5_00])]
    public function testAmountsMustBePositive(int $amount): void
    {
        $account = $this->open();
        self::assertRefused('amount.positive', fn () => $this->fixture->bank->accounts->deposit($account->id, $amount, 'x'));
        self::assertRefused('amount.positive', fn () => $this->fixture->bank->accounts->withdraw($account->id, $amount, 'x'));
    }

    public function testWithdrawalsRespectTheDailyLimit(): void
    {
        $account = $this->open(9_000_00);
        $accounts = $this->fixture->bank->accounts;
        $accounts->withdraw($account->id, 3_000_00, 'a');
        $accounts->withdraw($account->id, 2_000_00, 'b');
        self::assertRefused('limit.daily', fn () => $accounts->withdraw($account->id, 1, 'c'));
    }

    public function testWithdrawalsCannotExceedBalanceAndOverdraft(): void
    {
        $account = $this->open(100_00, 50_00);
        $accounts = $this->fixture->bank->accounts;
        self::assertRefused('funds.insufficient', fn () => $accounts->withdraw($account->id, 150_01, 'x'));
        self::assertSame(-50_00, $accounts->withdraw($account->id, 150_00, 'x'));
    }

    public function testFrozenAccountsTakeNoBookings(): void
    {
        $account = $this->open(100_00);
        $accounts = $this->fixture->bank->accounts;
        $account->freeze();
        self::assertRefused('account.notOpen', fn () => $accounts->deposit($account->id, 1_00, 'x'));
        self::assertRefused('account.notOpen', fn () => $accounts->withdraw($account->id, 1_00, 'x'));
        $account->unfreeze();
        self::assertSame(101_00, $accounts->deposit($account->id, 1_00, 'x'));
    }

    public function testOnlyEmptyAccountsClose(): void
    {
        $account = $this->open(10_00);
        $accounts = $this->fixture->bank->accounts;
        self::assertRefused('account.notEmpty', fn () => $accounts->close($account->id));
        $accounts->withdraw($account->id, 10_00, 'x');
        $accounts->close($account->id);
        self::assertSame(AccountStatus::Closed, $account->status());
        self::assertRefused('account.notFound', fn () => $accounts->close(Uuid::uuid4()->toString()));
    }

    public function testSummariesListOpenAccountsByProductThenBalance(): void
    {
        $customer = $this->fixture->newCustomer();
        $accounts = $this->fixture->bank->accounts;
        $a = $accounts->open($customer->id, 'SAV', 'EUR');
        $b = $accounts->open($customer->id, 'CUR', 'EUR');
        $c = $accounts->open($customer->id, 'CUR', 'EUR');
        $accounts->deposit($c->id, 50_00, 'x');
        $accounts->close($a->id);
        self::assertSame([$c->id, $b->id], array_column($accounts->summaries($customer->id), 'id'));
    }

    private function open(int $deposit = 0, int $overdraft = 0): Account
    {
        return $this->fixture->newAccount($this->fixture->newCustomer()->id, 'EUR', $deposit, $overdraft);
    }
}

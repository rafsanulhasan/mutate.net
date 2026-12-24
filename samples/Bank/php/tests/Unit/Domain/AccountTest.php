<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Domain;

use Bank\Domain\Account;
use Bank\Domain\AccountNotOpenException;
use Bank\Domain\AccountStatus;
use Bank\Domain\Date;
use Bank\Domain\EntryKind;
use Bank\Domain\InsufficientFundsException;
use Bank\Domain\LedgerEntry;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

final class AccountTest extends TestCase
{
    public function testCreditAndDebit(): void
    {
        $account = self::account(100_00);
        $account->credit(50_00);
        $account->debit(120_00);
        self::assertSame(-70_00, $account->balance());
        self::assertSame(30_00, $account->available());

        try {
            $account->debit(30_01);
            self::fail('The debit was booked.');
        } catch (InsufficientFundsException $e) {
            self::assertSame(30_00, $e->available);
        }
    }

    #[TestWith([0])]
    #[TestWith([-1_00])]
    public function testAmountsMustBePositive(int $amount): void
    {
        $account = self::account();
        self::assertThrows(\InvalidArgumentException::class, fn () => $account->credit($amount));
        self::assertThrows(\InvalidArgumentException::class, fn () => $account->debit($amount));
    }

    public function testFrozenAndClosedAccounts(): void
    {
        $account = self::account();
        $account->freeze();
        self::assertThrows(AccountNotOpenException::class, fn () => $account->credit(1_00));
        $account->unfreeze();
        $account->credit(1_00);
        self::assertThrows(\LogicException::class, $account->close(...));
        $account->debit(1_00);
        $account->close();
        self::assertSame(AccountStatus::Closed, $account->status());
        self::assertThrows(AccountNotOpenException::class, $account->freeze(...));
    }

    public function testOverdraftChanges(): void
    {
        $account = self::account(100_00);
        $account->debit(80_00);
        self::assertThrows(\LogicException::class, fn () => $account->changeOverdraft(50_00));
        self::assertThrows(\InvalidArgumentException::class, fn () => $account->changeOverdraft(-1_00));
        $account->changeOverdraft(80_00);
        self::assertSame(0, $account->available());
    }

    public function testLedgerEntriesKnowTheirSign(): void
    {
        self::assertSame(5_00, self::entry(EntryKind::Interest)->signedAmount());
        self::assertSame(-5_00, self::entry(EntryKind::Fee)->signedAmount());
    }

    private static function account(int $overdraft = 0): Account
    {
        return new Account(Uuid::uuid4()->toString(), Uuid::uuid4()->toString(), 'CUR', 'EUR', Date::of(2026, 1, 1), $overdraft);
    }

    private static function entry(EntryKind $kind): LedgerEntry
    {
        return new LedgerEntry(Uuid::uuid4()->toString(), Uuid::uuid4()->toString(), 5_00, 'EUR', $kind, new \DateTimeImmutable('@0'), 'i');
    }

    /** @param class-string<\Throwable> $expected */
    private static function assertThrows(string $expected, \Closure $action): void
    {
        $thrown = null;
        try {
            $action();
        } catch (\Throwable $e) {
            $thrown = $e::class;
        }

        self::assertSame($expected, $thrown);
    }
}

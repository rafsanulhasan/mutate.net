<?php

declare(strict_types=1);

namespace Bank\Tests\Integration\Application;

use Bank\Domain\EntryKind;
use Bank\Domain\LedgerEntry;
use Bank\Tests\AssertsRefusals;
use Bank\Tests\BankFixture;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

final class StatementServiceTest extends TestCase
{
    use AssertsRefusals;

    public function testAStatementTotalsTheMonth(): void
    {
        $fixture = BankFixture::create();
        $bank = $fixture->bank;
        $account = $fixture->newAccount($fixture->newCustomer()->id, deposit: 500_00);
        $bank->accounts->withdraw($account->id, 120_00, 'groceries');
        $bank->accounts->deposit($account->id, 20_00, 'refund');
        $bank->ledger->post(new LedgerEntry(
            id: Uuid::uuid4()->toString(),
            accountId: $account->id,
            amount: 100_00,
            currency: 'EUR',
            kind: EntryKind::Deposit,
            bookedAt: new \DateTimeImmutable('2026-05-15T10:00:00Z'),
            description: 'earlier',
        ));

        $statement = $bank->statements->build($account->id, 2026, 6);
        self::assertSame(100_00, $statement->opening);
        self::assertSame(500_00, $statement->closing);
        self::assertSame(520_00, $statement->credits);
        self::assertSame(120_00, $statement->debits);
        self::assertCount(3, $statement->lines);
        self::assertSame(520_00, $statement->byKind[EntryKind::Deposit->name]);

        $text = $statement->render();
        self::assertStringContainsString('Statement 2026-06', $text);
        self::assertStringContainsString('Closing balance 500.00', $text);
    }

    #[TestWith([0])]
    #[TestWith([13])]
    public function testTheMonthMustExist(int $month): void
    {
        $statements = BankFixture::create()->bank->statements;
        self::assertRefused('month.invalid', fn () => $statements->build(Uuid::uuid4()->toString(), 2026, $month));
    }

    public function testUnknownAccountsHaveNoStatement(): void
    {
        $statements = BankFixture::create()->bank->statements;
        self::assertRefused('account.notFound', fn () => $statements->build(Uuid::uuid4()->toString(), 2026, 6));
    }
}

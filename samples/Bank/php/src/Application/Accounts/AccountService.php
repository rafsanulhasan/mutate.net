<?php

declare(strict_types=1);

namespace Bank\Application\Accounts;

use Bank\Application\AccountRepository;
use Bank\Application\Clock;
use Bank\Application\CustomerRepository;
use Bank\Application\Ledger;
use Bank\Domain\Account;
use Bank\Domain\AccountStatus;
use Bank\Domain\Amount;
use Bank\Domain\BankException;
use Bank\Domain\Currencies;
use Bank\Domain\Date;
use Bank\Domain\EntryKind;
use Bank\Domain\LedgerEntry;
use Bank\Domain\RiskRating;
use Ramsey\Uuid\Uuid;

/** Opens accounts and books deposits and withdrawals. */
final readonly class AccountService
{
    /** The most a customer takes off an account in a day. */
    public const DAILY_WITHDRAWAL_LIMIT = 5_000_00;

    private const MAX_OPEN_ACCOUNTS = 10;

    public function __construct(
        private CustomerRepository $customers,
        private AccountRepository $accounts,
        private Ledger $ledger,
        private Clock $clock,
    ) {
    }

    /** Opens an account for a customer. */
    public function open(string $customerId, string $product, string $currency, int $overdraft = 0): Account
    {
        $customer = $this->customers->get($customerId) ?? throw BankException::notFound('customer');
        if (!Currencies::isSupported($currency)) {
            throw BankException::because('currency.unsupported', "{$currency} is not supported.");
        }

        $today = $this->clock->today();
        if ($overdraft > 0 && ($customer->risk->value >= RiskRating::High->value || !$customer->isAdultOn($today))) {
            throw BankException::because('overdraft.notAllowed', 'No overdraft for this customer.');
        }

        if (count($this->notClosed($customerId)) >= self::MAX_OPEN_ACCOUNTS) {
            throw BankException::because('account.tooMany', sprintf('A customer may hold at most %d open accounts.', self::MAX_OPEN_ACCOUNTS));
        }

        $account = new Account(Uuid::uuid4()->toString(), $customerId, $product, $currency, $today, $overdraft);
        $this->accounts->add($account);

        return $account;
    }

    /** Adds to an account and returns the new balance. */
    public function deposit(string $accountId, int $amount, string $description): int
    {
        if ($amount <= 0) {
            throw BankException::because('amount.positive', 'The amount must be positive.');
        }

        $account = $this->accounts->get($accountId) ?? throw BankException::notFound('account');
        if ($account->status() !== AccountStatus::Open) {
            throw BankException::because('account.notOpen', "The account is {$account->status()->name}.");
        }

        $account->credit($amount);
        $this->post($account, $amount, EntryKind::Deposit, $description);

        return $account->balance();
    }

    /** Takes off an account, within the daily limit, and returns the new balance. */
    public function withdraw(string $accountId, int $amount, string $description): int
    {
        if ($amount <= 0) {
            throw BankException::because('amount.positive', 'The amount must be positive.');
        }

        $account = $this->accounts->get($accountId) ?? throw BankException::notFound('account');
        if ($account->status() !== AccountStatus::Open) {
            throw BankException::because('account.notOpen', "The account is {$account->status()->name}.");
        }

        $today = $this->clock->today();
        $withdrawn = 0;
        foreach ($this->ledger->forAccount($accountId) as $entry) {
            if ($entry->kind === EntryKind::Withdrawal && Date::ofMoment($entry->bookedAt)->days === $today->days) {
                $withdrawn += $entry->amount;
            }
        }

        if ($withdrawn + $amount > self::DAILY_WITHDRAWAL_LIMIT) {
            throw BankException::because('limit.daily', sprintf('The daily limit of %s would be exceeded.', Amount::format(self::DAILY_WITHDRAWAL_LIMIT)));
        }

        if ($amount > $account->available()) {
            throw BankException::because('funds.insufficient', sprintf('Only %s is available.', Amount::format($account->available())));
        }

        $account->debit($amount);
        $this->post($account, $amount, EntryKind::Withdrawal, $description);

        return $account->balance();
    }

    /**
     * The accounts of a customer that are not closed, by product and then the highest balance first.
     *
     * @return list<AccountSummary>
     */
    public function summaries(string $customerId): array
    {
        $summaries = array_map(
            fn (Account $a): AccountSummary => new AccountSummary($a->id, $a->product, $a->currency, $a->balance(), $a->available(), $a->status()),
            $this->notClosed($customerId),
        );
        usort($summaries, fn (AccountSummary $a, AccountSummary $b): int => [$a->product, $b->balance] <=> [$b->product, $a->balance]);

        return $summaries;
    }

    /** Closes an empty account. */
    public function close(string $accountId): void
    {
        $account = $this->accounts->get($accountId) ?? throw BankException::notFound('account');
        if ($account->balance() !== 0) {
            throw BankException::because('account.notEmpty', 'Empty the account before closing it.');
        }

        $account->close();
    }

    /** @return list<Account> */
    private function notClosed(string $customerId): array
    {
        return array_values(array_filter(
            $this->accounts->byCustomer($customerId),
            fn (Account $account): bool => $account->status() !== AccountStatus::Closed,
        ));
    }

    private function post(Account $account, int $amount, EntryKind $kind, string $description): void
    {
        $this->ledger->post(new LedgerEntry(
            id: Uuid::uuid4()->toString(),
            accountId: $account->id,
            amount: $amount,
            currency: $account->currency,
            kind: $kind,
            bookedAt: $this->clock->now(),
            description: $description,
        ));
    }
}

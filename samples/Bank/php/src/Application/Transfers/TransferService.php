<?php

declare(strict_types=1);

namespace Bank\Application\Transfers;

use Bank\Application\AccountRepository;
use Bank\Application\Clock;
use Bank\Application\CustomerRepository;
use Bank\Application\ExchangeRates;
use Bank\Application\Ledger;
use Bank\Domain\Account;
use Bank\Domain\AccountStatus;
use Bank\Domain\Amount;
use Bank\Domain\BankException;
use Bank\Domain\Currencies;
use Bank\Domain\EntryKind;
use Bank\Domain\FixedPoint;
use Bank\Domain\LedgerEntry;
use Bank\Domain\Rate;
use Bank\Domain\RiskRating;
use Ramsey\Uuid\Uuid;

/** Moves money between accounts, across currencies, with fees and limits. */
final readonly class TransferService
{
    public const INSTANT_FEE = 50;
    public const FOREIGN_FEE_RATE = 2_500; // 0.25 %
    public const MINIMUM_FOREIGN_FEE = 2_00;
    public const LARGE_TRANSFER = 15_000_00;

    private const MAX_REFERENCE_LENGTH = 140;

    public function __construct(
        private AccountRepository $accounts,
        private CustomerRepository $customers,
        private Ledger $ledger,
        private ExchangeRates $rates,
        private Clock $clock,
    ) {
    }

    /** Moves an amount from one account to another. */
    public function transfer(TransferRequest $request): TransferReceipt
    {
        if ($request->amount <= 0) {
            throw BankException::because('amount.positive', 'The amount must be positive.');
        }

        if ($request->from === $request->to) {
            throw BankException::because('transfer.sameAccount', 'Pick two different accounts.');
        }

        if (trim($request->reference) === '' || mb_strlen($request->reference) > self::MAX_REFERENCE_LENGTH) {
            throw BankException::because('reference.invalid', 'A reference of 1 to 140 characters is required.');
        }

        $from = $this->accounts->get($request->from);
        $to = $this->accounts->get($request->to);
        if ($from === null || $to === null) {
            throw BankException::notFound('account');
        }

        if ($from->status() !== AccountStatus::Open || $to->status() !== AccountStatus::Open) {
            throw BankException::because('account.notOpen', 'Both accounts must be open.');
        }

        $owner = $this->customers->get($from->customerId) ?? throw BankException::notFound('customer');
        if ($request->amount >= self::LARGE_TRANSFER && $owner->risk->value >= RiskRating::High->value) {
            throw BankException::because('transfer.review', 'Large transfers of high-risk customers need a review.');
        }

        $rate = Rate::SCALE;
        $fee = $request->instant ? self::INSTANT_FEE : 0;
        if ($from->currency !== $to->currency) {
            $rate = $this->rates->rate($from->currency, $to->currency)
                ?? throw BankException::because('fx.unavailable', "No rate for {$from->currency}/{$to->currency}.");
            $fee += max(self::MINIMUM_FOREIGN_FEE, FixedPoint::divide($request->amount * self::FOREIGN_FEE_RATE, Rate::SCALE));
        }

        $debit = $request->amount + $fee;
        if ($debit > $from->available()) {
            throw BankException::because('funds.insufficient', sprintf('Only %s is available.', Amount::format($from->available())));
        }

        $credit = Currencies::round($request->amount * $rate, Rate::SCALE, $to->currency);
        if ($credit <= 0) {
            throw BankException::because('amount.tooSmall', "The amount is nothing in {$to->currency}.");
        }

        $from->debit($debit);
        $to->credit($credit);
        $this->post($from, $request->amount, EntryKind::TransferOut, $request->reference);
        if ($fee > 0) {
            $this->post($from, $fee, EntryKind::Fee, 'Transfer fee');
        }

        $this->post($to, $credit, EntryKind::TransferIn, $request->reference);

        return new TransferReceipt(Uuid::uuid4()->toString(), $debit, $credit, $fee, $rate);
    }

    /**
     * Runs the instant transfers first, then the smallest first. Each outcome is a receipt or the refusal.
     *
     * @param list<TransferRequest> $requests
     *
     * @return list<TransferReceipt|BankException>
     */
    public function batch(array $requests): array
    {
        usort($requests, fn (TransferRequest $a, TransferRequest $b): int => [$b->instant, $a->amount] <=> [$a->instant, $b->amount]);
        $outcomes = [];
        foreach ($requests as $request) {
            try {
                $outcomes[] = $this->transfer($request);
            } catch (BankException $refusal) {
                $outcomes[] = $refusal;
            }
        }

        return $outcomes;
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

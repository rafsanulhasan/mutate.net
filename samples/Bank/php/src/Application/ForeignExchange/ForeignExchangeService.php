<?php

declare(strict_types=1);

namespace Bank\Application\ForeignExchange;

use Bank\Application\AccountRepository;
use Bank\Application\Clock;
use Bank\Application\ContractRepository;
use Bank\Application\CustomerRepository;
use Bank\Application\Decision;
use Bank\Application\Ledger;
use Bank\Application\MonthEndParticipant;
use Bank\Application\MonthEndResult;
use Bank\Application\NotificationSender;
use Bank\Application\ProductContract;
use Bank\Application\ProductRequest;
use Bank\Application\RiskSignals;
use Bank\Domain\Account;
use Bank\Domain\AccountStatus;
use Bank\Domain\Amount;
use Bank\Domain\BankException;
use Bank\Domain\Date;
use Bank\Domain\EntryKind;
use Bank\Domain\LedgerEntry;
use Bank\Domain\Products\ForeignExchangePolicy;
use Bank\Domain\Rate;
use Ramsey\Uuid\Uuid;

/** Scores, opens and services Foreign Exchange contracts. */
final readonly class ForeignExchangeService implements MonthEndParticipant
{
    public const PRODUCT_CODE = 'FOR15';

    public function __construct(
        private CustomerRepository $customers,
        private AccountRepository $accounts,
        private Ledger $ledger,
        private ContractRepository $contracts,
        private NotificationSender $notifications,
        private Clock $clock,
        private ForeignExchangePolicy $policy = new ForeignExchangePolicy(),
        private ForeignExchangeCalculator $calculator = new ForeignExchangeCalculator(),
        private ForeignExchangeValidator $validator = new ForeignExchangeValidator(),
    ) {
    }

    public function product(): string
    {
        return self::PRODUCT_CODE;
    }

    /** Works out an offer, without booking anything. */
    public function quote(ProductRequest $request): ForeignExchangeQuote
    {
        $this->validator->ensureValid($request);
        $customer = $this->customers->get($request->customerId) ?? throw BankException::notFound('customer');
        $today = $this->clock->today();
        if (!$this->policy->isEligible($customer, $today)) {
            throw BankException::because('customer.notEligible', 'The customer may not hold this product.');
        }

        $tier = $this->policy->tierFor($customer, $request->amount);
        $review = $this->policy->needsManualReview($customer, $request->amount);
        $held = $this->accounts->byCustomer($customer->id);
        $ageDays = 0;
        foreach ($held as $account) {
            $ageDays = max($ageDays, $today->days - $account->openedOn->days);
        }

        $score = $this->calculator->score(new RiskSignals(
            amount: $request->amount,
            countryMismatch: $customer->country !== 'NL',
            newDevice: $held === [],
            recentAttempts: 0,
            accountAgeDays: $ageDays,
        ));
        $decision = $this->calculator->decide($score);
        if ($decision === Decision::Block) {
            throw BankException::because('risk.blocked', "Blocked with a score of {$score}.");
        }

        $rate = $score * intdiv(Rate::SCALE, 100);
        $fee = $this->calculator->fee($request->amount, $customer->country !== 'NL');
        $review = $review || $decision === Decision::Review;

        return new ForeignExchangeQuote($customer->id, $request->amount, $request->termMonths, $rate, $fee, $tier, $review);
    }

    /** Quotes, then books the contract on a new account and tells the customer. */
    public function open(ProductRequest $request): ProductContract
    {
        $quote = $this->quote($request);
        if ($quote->manualReview) {
            throw BankException::because('review.required', 'The request needs a manual review.');
        }

        $today = $this->clock->today();
        $account = new Account(Uuid::uuid4()->toString(), $request->customerId, self::PRODUCT_CODE, $request->currency, $today);
        $this->accounts->add($account);
        $this->post($account, $request->amount, EntryKind::Deposit, 'Funding');
        $this->post($account, $quote->monthlyAmount, EntryKind::Fee, 'Set-up charge');
        $contract = new ProductContract(
            id: Uuid::uuid4()->toString(),
            customerId: $request->customerId,
            accountId: $account->id,
            product: self::PRODUCT_CODE,
            amount: $request->amount,
            termMonths: $request->termMonths,
            rate: $quote->rate,
            tier: $quote->tier,
            startsOn: $today,
        );
        $this->contracts->add($contract);
        $this->notifications->send($request->customerId, self::PRODUCT_CODE . '.opened', [
            'amount' => Amount::format($request->amount),
            'rate' => Rate::percent($quote->rate),
            'tier' => $quote->tier->name,
        ]);

        return $contract;
    }

    /** Adds up the active contracts. */
    public function portfolio(): int
    {
        $today = $this->clock->today();
        $total = 0;
        foreach ($this->contracts->all() as $contract) {
            if ($contract->isActiveOn($today)) {
                $total += $contract->amount;
            }
        }

        return $total;
    }

    /**
     * Counts the contracts by the name of their tier.
     *
     * @return array<string, int>
     */
    public function tierMix(): array
    {
        $mix = [];
        foreach ($this->contracts->all() as $contract) {
            $mix[$contract->tier->name] = ($mix[$contract->tier->name] ?? 0) + 1;
        }

        return $mix;
    }

    /** Charges the volume of a month on every active contract with an open account. */
    public function applyMonthEnd(Date $monthEnd): MonthEndResult
    {
        $contracts = $this->contracts->all();
        usort($contracts, fn (ProductContract $a, ProductContract $b): int => $a->startsOn->days <=> $b->startsOn->days);
        $count = $charged = 0;
        foreach ($contracts as $contract) {
            if (!$contract->isActiveOn($monthEnd)) {
                continue;
            }

            $account = $this->accounts->get($contract->accountId);
            if ($account?->status() !== AccountStatus::Open) {
                continue;
            }

            $count++;
            $volume = 0;
            foreach ($this->ledger->forAccount($account->id) as $entry) {
                if (!$entry->isCredit() && $entry->kind !== EntryKind::Fee) {
                    $volume += $entry->amount;
                }
            }

            $fee = $this->calculator->fee($volume, false);
            if ($volume > 0) {
                $charged += $this->post($account, $fee, EntryKind::Fee, 'Monthly service charge');
            }
        }

        return new MonthEndResult(self::PRODUCT_CODE, $count, 0, $charged);
    }

    /** Books an amount, a debit up to what is available, and returns what was booked. */
    private function post(Account $account, int $amount, EntryKind $kind, string $description): int
    {
        $isCredit = $kind === EntryKind::Deposit || $kind === EntryKind::Interest || $kind === EntryKind::TransferIn;
        $booked = $isCredit ? $amount : min($amount, $account->available());
        if ($booked <= 0) {
            return 0;
        }

        if ($isCredit) {
            $account->credit($booked);
        } else {
            $account->debit($booked);
        }

        $this->ledger->post(new LedgerEntry(
            id: Uuid::uuid4()->toString(),
            accountId: $account->id,
            amount: $booked,
            currency: $account->currency,
            kind: $kind,
            bookedAt: $this->clock->now(),
            description: $description,
        ));

        return $booked;
    }
}

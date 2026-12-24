<?php

declare(strict_types=1);

namespace Bank\Application\PersonalLoan;

use Bank\Application\AccountRepository;
use Bank\Application\Clock;
use Bank\Application\ContractRepository;
use Bank\Application\CustomerRepository;
use Bank\Application\Ledger;
use Bank\Application\MonthEndParticipant;
use Bank\Application\MonthEndResult;
use Bank\Application\NotificationSender;
use Bank\Application\ProductContract;
use Bank\Application\ProductRequest;
use Bank\Domain\Account;
use Bank\Domain\AccountStatus;
use Bank\Domain\Amount;
use Bank\Domain\BankException;
use Bank\Domain\Date;
use Bank\Domain\EntryKind;
use Bank\Domain\FixedPoint;
use Bank\Domain\LedgerEntry;
use Bank\Domain\Products\PersonalLoanPolicy;
use Bank\Domain\Rate;
use Ramsey\Uuid\Uuid;

/** Quotes, opens and services Personal Loan contracts, loans that are paid off monthly. */
final readonly class PersonalLoanService implements MonthEndParticipant
{
    public const PRODUCT_CODE = 'PER12';

    public function __construct(
        private CustomerRepository $customers,
        private AccountRepository $accounts,
        private Ledger $ledger,
        private ContractRepository $contracts,
        private NotificationSender $notifications,
        private Clock $clock,
        private PersonalLoanPolicy $policy = new PersonalLoanPolicy(),
        private PersonalLoanCalculator $calculator = new PersonalLoanCalculator(),
        private PersonalLoanValidator $validator = new PersonalLoanValidator(),
    ) {
    }

    public function product(): string
    {
        return self::PRODUCT_CODE;
    }

    /** Works out an offer, without booking anything. */
    public function quote(ProductRequest $request): PersonalLoanQuote
    {
        $this->validator->ensureValid($request);
        $customer = $this->customers->get($request->customerId) ?? throw BankException::notFound('customer');
        if (!$this->policy->isEligible($customer, $this->clock->today())) {
            throw BankException::because('customer.notEligible', 'The customer may not hold this product.');
        }

        $tier = $this->policy->tierFor($customer, $request->amount);
        $review = $this->policy->needsManualReview($customer, $request->amount);
        $apr = $this->calculator->apr($customer->risk, $request->termMonths) - $this->policy->tierDiscount($tier);
        $payment = $this->calculator->monthlyPayment($request->amount, $request->termMonths, $apr);
        if (!$this->calculator->isAffordable($payment, $customer->monthlyIncome)) {
            throw BankException::because('loan.unaffordable', sprintf('A payment of %s is too high for the income.', Amount::format($payment)));
        }

        return new PersonalLoanQuote($customer->id, $request->amount, $request->termMonths, $apr, $payment, $tier, $review);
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
        $account->changeOverdraft($request->amount);
        $this->post($account, $request->amount, EntryKind::Payment, 'Loan disbursement');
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

    /** Books the instalment and interest of a month on every active contract with an open account. */
    public function applyMonthEnd(Date $monthEnd): MonthEndResult
    {
        $contracts = $this->contracts->all();
        usort($contracts, fn (ProductContract $a, ProductContract $b): int => $a->startsOn->days <=> $b->startsOn->days);
        $count = $credited = $charged = 0;
        foreach ($contracts as $contract) {
            if (!$contract->isActiveOn($monthEnd)) {
                continue;
            }

            $account = $this->accounts->get($contract->accountId);
            if ($account?->status() !== AccountStatus::Open) {
                continue;
            }

            $count++;
            $payment = $this->calculator->monthlyPayment($contract->amount, $contract->termMonths, $contract->rate);
            $debt = max(0, -$account->balance());
            $interest = FixedPoint::divide($debt * $contract->rate, 12 * Rate::SCALE);
            $credited += $this->post($account, $payment, EntryKind::Deposit, 'Instalment received');
            $charged += $this->post($account, $interest, EntryKind::Fee, 'Loan interest');
        }

        return new MonthEndResult(self::PRODUCT_CODE, $count, $credited, $charged);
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

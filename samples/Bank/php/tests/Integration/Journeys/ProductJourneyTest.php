<?php

declare(strict_types=1);

namespace Bank\Tests\Integration\Journeys;

use Bank\Application\ProductContract;
use Bank\Application\ProductRequest;
use Bank\Bank;
use Bank\Domain\Amount;
use Bank\Domain\BankError;
use Bank\Domain\Date;
use Bank\Domain\RiskRating;
use Bank\Domain\Segment;
use Bank\Tests\AssertsRefusals;
use Bank\Tests\BankFixture;
use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;
use Ramsey\Uuid\Uuid;

/**
 * Every product from the first request to month end, through validator, policy, calculator, service, mapper, ledger
 * and notifications together. The unit tests check each part on its own and leave mutants alive that only show when
 * the parts meet: a message nobody reads, a limit that is off by one, a fee that never reaches the ledger.
 */
final class ProductJourneyTest extends TestCase
{
    use AssertsRefusals;

    private BankFixture $fixture;

    private Bank $bank;

    protected function setUp(): void
    {
        $this->fixture = BankFixture::empty();
        $this->bank = $this->fixture->bank;
    }

    /** @return iterable<string, array{string}> */
    public static function codes(): iterable
    {
        foreach (Bank::PRODUCT_CODES as $code) {
            yield $code => [$code];
        }
    }

    #[TestWith(['SAV7', 1_000_000_00, 0, 0])]
    #[TestWith(['CHE8', 250_000_00, 0, 0])]
    #[TestWith(['TER11', 2_000_000_00, 3, 120])]
    #[TestWith(['REW7', 100_000_00, 0, 0])]
    #[TestWith(['MOR8', 1_500_000_00, 60, 360])]
    #[TestWith(['PER12', 75_000_00, 6, 96])]
    #[TestWith(['CAR7', 120_000_00, 12, 84])]
    #[TestWith(['CRE10', 25_000_00, 1, 36])]
    #[TestWith(['PAY8', 500_000_00, 0, 0])]
    #[TestWith(['FRA5', 10_000_000_00, 0, 0])]
    #[TestWith(['FOR15', 1_000_000_00, 0, 0])]
    #[TestWith(['COM10', 10_000_000_00, 0, 0])]
    public function testARequestOverTheLimitsIsToldEveryReason(string $code, int $maxAmount, int $minTerm, int $maxTerm): void
    {
        $product = Product::of($code, $this->bank);
        $termRange = "term.range: The term must be {$minTerm} to {$maxTerm} months.";
        self::assertReasons(
            [
                'customer.required: A customer is required.',
                sprintf('amount.max: The amount may not exceed %d.', $maxAmount / 100),
                $termRange,
                'currency.unsupported: The currency is not supported.',
                'purpose.length: The purpose is too long.',
            ],
            fn () => ($product->open)(new ProductRequest(Uuid::NIL, $maxAmount + 1, $maxTerm + 1, 'XYZ', str_repeat('x', 201))),
        );

        $unknown = Uuid::uuid4()->toString();
        self::assertReasons(
            ['amount.positive: The amount must be positive.', $termRange],
            fn () => ($product->open)(new ProductRequest($unknown, 0, $minTerm - 1)),
        );

        // The limits themselves are allowed; what is wrong here is only the customer.
        foreach ([$minTerm, $maxTerm] as $term) {
            self::assertReasons(
                ['customer.notFound: customer was not found.'],
                fn () => ($product->open)(new ProductRequest($unknown, $maxAmount, $term, purpose: str_repeat('x', 200))),
            );
        }
    }

    #[DataProvider('codes')]
    public function testCustomersTheProductIsNotForAreToldWhy(string $code): void
    {
        $product = Product::of($code, $this->bank);
        $abroad = $this->fixture->newCustomer('PT');
        self::assertReasons(['customer.notEligible: The customer may not hold this product.'], fn () => $product->openFor($abroad, 1_000_00));

        $highRisk = $this->fixture->newCustomer(segment: Segment::Business, monthlyIncome: 60_000_00);
        self::assertSame(RiskRating::High, $highRisk->risk);
        self::assertReasons(['review.required: The request needs a manual review.'], fn () => $product->openFor($highRisk, 1_000_00));
        self::assertSame(0, ($product->portfolio)());
    }

    #[TestWith(['SAV7', '2.03 %', 'open-ended'])]
    #[TestWith(['CHE8', '0.28 %', 'open-ended'])]
    #[TestWith(['TER11', '3.13 %', '3 years'])]
    #[TestWith(['REW7', '0.98 %', 'open-ended'])]
    #[TestWith(['MOR8', '3.40 %', '5 years 6 months'])]
    #[TestWith(['PER12', '6.40 %', '3 years'])]
    #[TestWith(['CAR7', '5.00 %', '3 years'])]
    #[TestWith(['CRE10', '14.90 %', '3 years'])]
    public function testAContractIsShownAndAnnounced(string $code, string $rate, string $term): void
    {
        $product = Product::of($code, $this->bank);
        $contract = $product->openFor($this->fixture->newCustomer(monthlyIncome: 9_000_00), 10_000_00);
        $reference = $code . '-' . strtoupper(substr($contract->id, 0, 8));
        self::assertSame(["{$reference} | 10,000.00 | {$rate} | silver | {$term} | active"], $product->show($contract->startsOn, $contract));

        $sent = $this->bank->notifications->sent();
        self::assertCount(1, $sent);
        self::assertSame(['amount' => '10000.00', 'rate' => $rate, 'tier' => 'Silver'], $sent[0]->values);
    }

    #[DataProvider('codes')]
    public function testThePortfolioAddsUpContractsAndTiers(string $code): void
    {
        $product = Product::of($code, $this->bank);
        $retail = $this->fixture->newCustomer(monthlyIncome: 9_000_00);
        $premier = $this->fixture->newCustomer(segment: Segment::Premier, monthlyIncome: 9_000_00);
        $small = $product->openFor($retail, 600_00);
        $other = $product->openFor($retail, 700_00);
        $silver = $product->openFor($premier, 800_00);
        self::assertSame(2_100_00, ($product->portfolio)());
        self::assertSame(['Bronze' => 2, 'Silver' => 1], ($product->tierMix)());

        $amounts = array_map(fn (string $line): string => explode(' | ', $line)[1], $product->show($small->startsOn, $small, $silver, $other));
        self::assertSame(['800.00', '700.00', '600.00'], $amounts);
        self::assertStringEndsWith('pending', $product->show($small->startsOn->addDays(-1), $small)[0]);
    }

    #[DataProvider('codes')]
    public function testMonthEndPassesOverFrozenAccounts(string $code): void
    {
        $product = Product::of($code, $this->bank);
        $customer = $this->fixture->newCustomer(monthlyIncome: 9_000_00);
        $frozen = $product->openFor($customer, 1_000_00);
        $open = $product->openFor($customer, 1_000_00);
        $this->bank->accountRepository->get($frozen->accountId)?->freeze();
        $before = $this->bookings($frozen);

        $result = ($product->applyMonthEnd)(Date::of(2026, 6, 30));
        self::assertSame($code, $result->product);
        self::assertSame(1, $result->contracts);
        self::assertSame($before, $this->bookings($frozen));

        $booked = 0;
        foreach ($this->bank->ledger->forAccount($open->accountId) as $entry) {
            $booked += $entry->signedAmount();
        }

        self::assertSame($booked, $this->bank->accountRepository->get($open->accountId)?->balance());
    }

    #[TestWith(['SAV7', 'Cash -400.00, Monthly fee -4.00, Monthly fee -4.00, Monthly interest 0.75, Monthly interest 0.87, Opening deposit 1000.00', '0.75/4.00, 0.87/4.00'])]
    #[TestWith(['CHE8', 'Cash -400.00, Monthly interest 0.05, Monthly interest 0.18, Opening deposit 1000.00', '0.05/0.00, 0.18/0.00'])]
    #[TestWith(['TER11', 'Cash -400.00, Monthly fee -5.00, Monthly fee -5.00, Monthly interest 1.25, Monthly interest 1.37, Opening deposit 1000.00', '1.25/5.00, 1.37/5.00'])]
    #[TestWith(['REW7', 'Cash -400.00, Monthly interest 0.25, Monthly interest 0.38, Opening deposit 1000.00', '0.25/0.00, 0.38/0.00'])]
    #[TestWith(['MOR8', 'Instalment received 16.86, Instalment received 16.86, Loan disbursement -1000.00, Loan interest -3.21, Loan interest -3.25', '16.86/3.25, 16.86/3.21'])]
    #[TestWith(['PER12', 'Instalment received 30.83, Instalment received 30.83, Loan disbursement -1000.00, Loan interest -5.61, Loan interest -5.75', '30.83/5.75, 30.83/5.61'])]
    #[TestWith(['CAR7', 'Instalment received 30.20, Instalment received 30.20, Loan disbursement -1000.00, Loan interest -4.47, Loan interest -4.58', '30.20/4.58, 30.20/4.47'])]
    #[TestWith(['CRE10', 'Instalment received 34.86, Instalment received 34.86, Loan disbursement -1000.00, Loan interest -12.55, Loan interest -12.83', '34.86/12.83, 34.86/12.55'])]
    #[TestWith(['PAY8', 'Cash -400.00, Funding 1000.00, Monthly service charge -0.60, Monthly service charge -0.60, Set-up charge -1.50', '0.00/0.60, 0.00/0.60'])]
    #[TestWith(['FRA5', 'Cash -400.00, Funding 1000.00', '0.00/0.00, 0.00/0.00'])]
    #[TestWith(['FOR15', 'Cash -400.00, Funding 1000.00, Monthly service charge -1.60, Monthly service charge -1.60, Set-up charge -4.00', '0.00/1.60, 0.00/1.60'])]
    #[TestWith(['COM10', 'Cash -400.00, Funding 1000.00, Monthly service charge -0.40, Monthly service charge -0.40, Set-up charge -1.00', '0.00/0.40, 0.00/0.40'])]
    public function testTheLedgerTellsTheWholeStory(string $code, string $bookings, string $totals): void
    {
        $product = Product::of($code, $this->bank);
        $contract = $product->openFor($this->fixture->newCustomer(monthlyIncome: 9_000_00), 1_000_00);
        $withdraw = fn () => $this->bank->accounts->withdraw($contract->accountId, 400_00, 'Cash');
        if (str_starts_with($bookings, 'Cash')) {
            $withdraw();
        } else {
            // A loan account has nothing to withdraw.
            self::assertRefused('funds.insufficient', $withdraw);
        }

        $booked = [];
        foreach ([Date::of(2026, 6, 30), Date::of(2028, 7, 31)] as $monthEnd) {
            $result = ($product->applyMonthEnd)($monthEnd);
            $booked[] = Amount::format($result->credited) . '/' . Amount::format($result->charged);
        }

        self::assertSame($bookings, implode(', ', $this->bookings($contract)));
        self::assertSame($totals, implode(', ', $booked));
    }

    /**
     * Checks every error of a refused request, as "code: message".
     *
     * @param list<string> $expected
     */
    private static function assertReasons(array $expected, \Closure $action): void
    {
        self::assertSame($expected, array_map(fn (BankError $e): string => "{$e->code}: {$e->message}", self::refusalOf($action)->errors));
    }

    /**
     * The bookings on the account of a contract, sorted by text.
     *
     * @return list<string>
     */
    private function bookings(ProductContract $contract): array
    {
        $lines = [];
        foreach ($this->bank->ledger->forAccount($contract->accountId) as $entry) {
            $lines[] = $entry->description . ' ' . Amount::format($entry->signedAmount());
        }

        sort($lines);

        return $lines;
    }
}

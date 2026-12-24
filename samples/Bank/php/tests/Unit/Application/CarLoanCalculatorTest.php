<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Application;

use Bank\Application\CarLoan\CarLoanCalculator;
use Bank\Domain\RiskRating;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

final class CarLoanCalculatorTest extends TestCase
{
    private CarLoanCalculator $calculator;

    protected function setUp(): void
    {
        $this->calculator = new CarLoanCalculator();
    }

    #[TestWith([RiskRating::Low, 12, 55_000])]
    #[TestWith([RiskRating::Medium, 49, 75_000])]
    #[TestWith([RiskRating::High, 48, 95_000])]
    #[TestWith([RiskRating::Prohibited, 60, 120_000])]
    public function testAprAddsRiskAndLongTermMarginsWithinBounds(RiskRating $risk, int $months, int $expected): void
    {
        self::assertSame($expected, $this->calculator->apr($risk, $months));
    }

    #[TestWith([10_000_00, 12, 50_000, 856_07])]
    #[TestWith([250_000_00, 240, 40_000, 1_514_95])]
    #[TestWith([5_000_00, 36, 120_000, 166_07])]
    public function testMonthlyPaymentAmortizesThePrincipal(int $principal, int $months, int $rate, int $expected): void
    {
        self::assertEqualsWithDelta($expected, $this->calculator->monthlyPayment($principal, $months, $rate), 2);
    }

    public function testZeroRateSplitsThePrincipalEvenly(): void
    {
        self::assertSame(100_00, $this->calculator->monthlyPayment(1_200_00, 12, 0));
    }

    public function testNothingToPayWithoutPrincipalOrTerm(): void
    {
        self::assertSame(0, $this->calculator->monthlyPayment(0, 12, 50_000));
        self::assertSame(0, $this->calculator->monthlyPayment(1_000_00, 0, 50_000));
    }

    #[TestWith([100_00, 4_000_00, true])]
    #[TestWith([800_01, 4_000_00, false])]
    public function testAffordabilityComparesThePaymentWithIncome(int $payment, int $income, bool $expected): void
    {
        self::assertSame($expected, $this->calculator->isAffordable($payment, $income));
    }

    public function testSchedulePaysOffTheLoan(): void
    {
        $lines = $this->calculator->schedule(6_000_00, 24, 60_000);
        self::assertCount(24, $lines);
        self::assertSame(0, $lines[23]->remaining);
        self::assertSame(30_00, $lines[0]->interest);
        self::assertSame(6_000_00, array_sum(array_column($lines, 'principal')));
    }
}

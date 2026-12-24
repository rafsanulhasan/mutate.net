<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Application;

use Bank\Application\TermDeposit\TermDepositCalculator;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

final class TermDepositCalculatorTest extends TestCase
{
    private TermDepositCalculator $calculator;

    protected function setUp(): void
    {
        $this->calculator = new TermDepositCalculator();
    }

    #[TestWith([9_999_00, 0, 25_000])]
    #[TestWith([10_000_00, 12, 27_500])]
    #[TestWith([100_000_00, 30, 32_500])]
    #[TestWith([200_000_00, 36, 32_500])]
    public function testAnnualRateFollowsTheBalanceTiers(int $balance, int $tenure, int $expected): void
    {
        self::assertSame($expected, $this->calculator->annualRate($balance, $tenure));
    }

    #[TestWith([0, 0, 0])]
    #[TestWith([10_500_00, 0, 24_06])]
    #[TestWith([101_000_00, 30, 273_54])]
    public function testMonthlyInterestIsRoundedToCents(int $balance, int $tenure, int $expected): void
    {
        self::assertSame($expected, $this->calculator->monthlyInterest($balance, $tenure));
    }

    #[TestWith([-1_00, 3, 15_00])]
    #[TestWith([0, 0, 0])]
    #[TestWith([10_00, 1000, 50_00])]
    public function testFeeChargesLowBalancesAndExtraTransactionsUpToTheCap(int $balance, int $transactions, int $expected): void
    {
        self::assertSame($expected, $this->calculator->fee($balance, $transactions));
    }

    public function testProjectionCompoundsInterestLessFees(): void
    {
        self::assertSame(10_278_49, $this->calculator->project(10_000_00, 12));
    }

    public function testInterestScheduleHasALinePerMonth(): void
    {
        $schedule = $this->calculator->interestSchedule(100_000_00, 3, 23);
        self::assertCount(3, $schedule);
        self::assertSame(250_00, $schedule[0]);
        self::assertGreaterThanOrEqual($schedule[0], $schedule[2]);
    }
}

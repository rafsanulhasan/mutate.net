<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Application;

use Bank\Application\Savings\SavingsCalculator;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

final class SavingsCalculatorTest extends TestCase
{
    private SavingsCalculator $calculator;

    protected function setUp(): void
    {
        $this->calculator = new SavingsCalculator();
    }

    #[TestWith([4_999_00, 0, 15_000])]
    #[TestWith([5_000_00, 12, 19_000])]
    #[TestWith([50_000_00, 30, 26_500])]
    #[TestWith([100_000_00, 36, 26_500])]
    public function testAnnualRateFollowsTheBalanceTiers(int $balance, int $tenure, int $expected): void
    {
        self::assertSame($expected, $this->calculator->annualRate($balance, $tenure));
    }

    #[TestWith([0, 0, 0])]
    #[TestWith([5_500_00, 0, 8_71])]
    #[TestWith([51_000_00, 30, 112_62])]
    public function testMonthlyInterestIsRoundedToCents(int $balance, int $tenure, int $expected): void
    {
        self::assertSame($expected, $this->calculator->monthlyInterest($balance, $tenure));
    }

    #[TestWith([999_00, 8, 4_75])]
    #[TestWith([1_000_00, 5, 0])]
    #[TestWith([1_010_00, 1005, 15_00])]
    public function testFeeChargesLowBalancesAndExtraTransactionsUpToTheCap(int $balance, int $transactions, int $expected): void
    {
        self::assertSame($expected, $this->calculator->fee($balance, $transactions));
    }

    public function testProjectionCompoundsInterestLessFees(): void
    {
        self::assertSame(5_095_83, $this->calculator->project(5_000_00, 12));
    }

    public function testInterestScheduleHasALinePerMonth(): void
    {
        $schedule = $this->calculator->interestSchedule(50_000_00, 3, 23);
        self::assertCount(3, $schedule);
        self::assertSame(100_00, $schedule[0]);
        self::assertGreaterThanOrEqual($schedule[0], $schedule[2]);
    }
}

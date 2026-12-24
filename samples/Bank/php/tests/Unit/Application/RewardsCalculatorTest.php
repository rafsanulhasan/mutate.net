<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Application;

use Bank\Application\Rewards\RewardsCalculator;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

final class RewardsCalculatorTest extends TestCase
{
    private RewardsCalculator $calculator;

    protected function setUp(): void
    {
        $this->calculator = new RewardsCalculator();
    }

    #[TestWith([999_00, 0, 5_000])]
    #[TestWith([1_000_00, 12, 7_000])]
    #[TestWith([10_000_00, 30, 10_000])]
    #[TestWith([20_000_00, 36, 10_000])]
    public function testAnnualRateFollowsTheBalanceTiers(int $balance, int $tenure, int $expected): void
    {
        self::assertSame($expected, $this->calculator->annualRate($balance, $tenure));
    }

    #[TestWith([0, 0, 0])]
    #[TestWith([1_500_00, 0, 88])]
    #[TestWith([11_000_00, 30, 9_17])]
    public function testMonthlyInterestIsRoundedToCents(int $balance, int $tenure, int $expected): void
    {
        self::assertSame($expected, $this->calculator->monthlyInterest($balance, $tenure));
    }

    #[TestWith([249_00, 13, 2_15])]
    #[TestWith([250_00, 10, 0])]
    #[TestWith([260_00, 1010, 6_00])]
    public function testFeeChargesLowBalancesAndExtraTransactionsUpToTheCap(int $balance, int $transactions, int $expected): void
    {
        self::assertSame($expected, $this->calculator->fee($balance, $transactions));
    }

    public function testProjectionCompoundsInterestLessFees(): void
    {
        self::assertSame(1_007_03, $this->calculator->project(1_000_00, 12));
    }

    public function testInterestScheduleHasALinePerMonth(): void
    {
        $schedule = $this->calculator->interestSchedule(10_000_00, 3, 23);
        self::assertCount(3, $schedule);
        self::assertSame(7_08, $schedule[0]);
        self::assertGreaterThanOrEqual($schedule[0], $schedule[2]);
    }
}

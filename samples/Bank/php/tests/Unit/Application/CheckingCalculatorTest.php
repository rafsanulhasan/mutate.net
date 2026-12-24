<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Application;

use Bank\Application\Checking\CheckingCalculator;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

final class CheckingCalculatorTest extends TestCase
{
    private CheckingCalculator $calculator;

    protected function setUp(): void
    {
        $this->calculator = new CheckingCalculator();
    }

    #[TestWith([2_499_00, 0, 1_000])]
    #[TestWith([2_500_00, 12, 1_500])]
    #[TestWith([25_000_00, 30, 5_000])]
    #[TestWith([50_000_00, 36, 5_000])]
    public function testAnnualRateFollowsTheBalanceTiers(int $balance, int $tenure, int $expected): void
    {
        self::assertSame($expected, $this->calculator->annualRate($balance, $tenure));
    }

    #[TestWith([0, 0, 0])]
    #[TestWith([3_000_00, 0, 38])]
    #[TestWith([26_000_00, 30, 10_83])]
    public function testMonthlyInterestIsRoundedToCents(int $balance, int $tenure, int $expected): void
    {
        self::assertSame($expected, $this->calculator->monthlyInterest($balance, $tenure));
    }

    #[TestWith([499_00, 23, 7_80])]
    #[TestWith([500_00, 20, 0])]
    #[TestWith([510_00, 1020, 25_00])]
    public function testFeeChargesLowBalancesAndExtraTransactionsUpToTheCap(int $balance, int $transactions, int $expected): void
    {
        self::assertSame($expected, $this->calculator->fee($balance, $transactions));
    }

    public function testProjectionCompoundsInterestLessFees(): void
    {
        self::assertSame(2_503_72, $this->calculator->project(2_500_00, 12));
    }

    public function testInterestScheduleHasALinePerMonth(): void
    {
        $schedule = $this->calculator->interestSchedule(25_000_00, 3, 23);
        self::assertCount(3, $schedule);
        self::assertSame(5_21, $schedule[0]);
        self::assertGreaterThanOrEqual($schedule[0], $schedule[2]);
    }
}

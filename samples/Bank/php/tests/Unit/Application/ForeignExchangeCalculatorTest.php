<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Application;

use Bank\Application\ForeignExchange\ForeignExchangeCalculator;
use Bank\Application\Decision;
use Bank\Application\RiskSignals;
use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

final class ForeignExchangeCalculatorTest extends TestCase
{
    private ForeignExchangeCalculator $calculator;

    protected function setUp(): void
    {
        $this->calculator = new ForeignExchangeCalculator();
    }

    #[DataProvider('signals')]
    public function testScoreWeighsTheSignals(RiskSignals $signals, int $expected): void
    {
        self::assertSame($expected, $this->calculator->score($signals));
    }

    /** @return iterable<string, array{RiskSignals, int}> */
    public static function signals(): iterable
    {
        yield 'nothing' => [new RiskSignals(100_00, accountAgeDays: 400), 0];
        yield 'medium amount abroad' => [new RiskSignals(5_001_00, countryMismatch: true, recentAttempts: 1, accountAgeDays: 400), 45];
        yield 'high amount on a new device' => [new RiskSignals(20_001_00, countryMismatch: true, newDevice: true, recentAttempts: 2, accountAgeDays: 10), 90];
        yield 'everything' => [new RiskSignals(20_001_00, countryMismatch: true, newDevice: true, recentAttempts: 9, accountAgeDays: 1), 100];
        yield 'at the limits' => [new RiskSignals(5_000_00, newDevice: true, accountAgeDays: 30), 10];
    }

    #[TestWith([80, Decision::Block])]
    #[TestWith([45, Decision::Review])]
    #[TestWith([44, Decision::Approve])]
    public function testDecisionFollowsTheThresholds(int $score, Decision $expected): void
    {
        self::assertSame($expected, $this->calculator->decide($score));
    }

    #[TestWith([100_00, false, 1_00])]
    #[TestWith([100_000_00, true, 75_00])]
    #[TestWith([5_000_00, false, 20_00])]
    public function testFeeHasAFloorACapAndASurcharge(int $amount, bool $international, int $expected): void
    {
        self::assertSame($expected, $this->calculator->fee($amount, $international));
    }

    public function testSummaryCountsDecisions(): void
    {
        $summary = $this->calculator->summarize([
            new RiskSignals(1_00, accountAgeDays: 400),
            new RiskSignals(1_00, accountAgeDays: 400),
            new RiskSignals(20_001_00, countryMismatch: true, newDevice: true, recentAttempts: 9, accountAgeDays: 1),
        ]);
        self::assertSame(['Approve' => 2, 'Block' => 1], $summary);
    }
}

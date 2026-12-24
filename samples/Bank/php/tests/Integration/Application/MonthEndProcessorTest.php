<?php

declare(strict_types=1);

namespace Bank\Tests\Integration\Application;

use Bank\Application\MonthEnd\MonthEndProcessor;
use Bank\Domain\Date;
use Bank\Tests\BankFixture;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

final class MonthEndProcessorTest extends TestCase
{
    public function testMonthEndProcessesEveryProduct(): void
    {
        $fixture = BankFixture::endToEnd();
        $fixture->customerWithEveryProduct();
        $report = $fixture->bank->monthEnd->run(MonthEndProcessor::lastDayOf(2026, 6));
        self::assertCount(12, $report->products);
        self::assertGreaterThanOrEqual(12, $report->contracts());
        self::assertGreaterThan(0, $report->totalCredited());
        self::assertGreaterThan(0, $report->totalCharged());
        self::assertNotNull($report->largest());

        $codes = array_column($report->products, 'product');
        $sorted = $codes;
        sort($sorted);
        self::assertSame($sorted, $codes);
    }

    public function testMonthEndIsRefusedMidMonth(): void
    {
        $monthEnd = BankFixture::endToEnd()->bank->monthEnd;
        $this->expectException(\InvalidArgumentException::class);
        $monthEnd->run(Date::of(2026, 6, 15));
    }

    #[TestWith([2026, 2, '2026-02-28'])]
    #[TestWith([2028, 2, '2028-02-29'])]
    #[TestWith([2026, 12, '2026-12-31'])]
    public function testLastDayOfAMonth(int $year, int $month, string $expected): void
    {
        self::assertSame($expected, (string) MonthEndProcessor::lastDayOf($year, $month));
    }
}

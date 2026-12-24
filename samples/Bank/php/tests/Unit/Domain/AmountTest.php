<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Domain;

use Bank\Domain\Amount;
use Bank\Domain\FixedPoint;
use Bank\Domain\Rate;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

final class AmountTest extends TestCase
{
    #[TestWith([0, 7, 0])]
    #[TestWith([12, 4, 3])]
    #[TestWith([7, 3, 2])]
    #[TestWith([8, 3, 3])]
    #[TestWith([5, 2, 2])]
    #[TestWith([7, 2, 4])]
    #[TestWith([-5, 2, -2])]
    #[TestWith([-7, 2, -4])]
    #[TestWith([-7, 3, -2])]
    #[TestWith([-8, 3, -3])]
    public function testDivisionRoundsHalfToEven(int $dividend, int $divisor, int $expected): void
    {
        self::assertSame($expected, FixedPoint::divide($dividend, $divisor));
    }

    #[TestWith([0, '0.00', '0.00'])]
    #[TestWith([5, '0.05', '0.05'])]
    #[TestWith([-5, '-0.05', '-0.05'])]
    #[TestWith([999_99, '999.99', '999.99'])]
    #[TestWith([1_000_00, '1000.00', '1,000.00'])]
    #[TestWith([-100_000_00, '-100000.00', '-100,000.00'])]
    #[TestWith([1_234_567_89, '1234567.89', '1,234,567.89'])]
    public function testAmountsAsText(int $amount, string $text, string $grouped): void
    {
        self::assertSame($text, Amount::format($amount));
        self::assertSame($grouped, Amount::formatGrouped($amount));
    }

    #[TestWith([42_500, '4.25 %'])]
    #[TestWith([16_250, '1.63 %'])]
    #[TestWith([20_250, '2.03 %'])]
    #[TestWith([-16_250, '-1.63 %'])]
    #[TestWith([Rate::SCALE, '100.00 %'])]
    public function testRatesAsPercentRoundHalfAwayFromZero(int $rate, string $expected): void
    {
        self::assertSame($expected, Rate::percent($rate));
    }
}

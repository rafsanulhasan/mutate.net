<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Domain;

use Bank\Domain\Currencies;
use Bank\Domain\CurrencyMismatchException;
use Bank\Domain\Money;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

final class MoneyTest extends TestCase
{
    #[TestWith([10_2500, 4_7500, 15_0000])]
    #[TestWith([-3_0000, 3_0000, 0])]
    #[TestWith([1000, 2000, 3000])]
    public function testAdding(int $a, int $b, int $sum): void
    {
        self::assertEquals(self::eur($sum), self::eur($a)->add(self::eur($b)));
    }

    public function testCurrenciesDoNotAdd(): void
    {
        $this->expectException(CurrencyMismatchException::class);
        self::eur(1_0000)->add(new Money(1_0000, 'USD'));
    }

    public function testCurrenciesDoNotCompare(): void
    {
        $this->expectException(CurrencyMismatchException::class);
        self::eur(1_0000)->isMoreThan(new Money(1_0000, 'USD'));
    }

    public function testComparisons(): void
    {
        [$one, $two] = [self::eur(1_0000), self::eur(2_0000)];
        self::assertTrue($two->isMoreThan($one));
        self::assertTrue($one->isLessThan($two));
        self::assertTrue($one->isAtMost(self::eur(1_0000)));
        self::assertTrue($two->isAtLeast($one));
        self::assertFalse($one->isAtLeast($two));

        $difference = $one->subtract($two);
        self::assertEquals(self::eur(-1_0000), $difference);
        self::assertTrue($difference->isNegative());
        self::assertEquals($one, $difference->abs());
    }

    #[TestWith([2_3450, 'EUR', 2_3400])]
    #[TestWith([2_3550, 'EUR', 2_3600])]
    #[TestWith([123_5000, 'JPY', 124_0000])]
    public function testRoundingFollowsTheCurrency(int $amount, string $currency, int $expected): void
    {
        self::assertSame($expected, (new Money($amount, $currency))->round()->amount);
    }

    public function testText(): void
    {
        self::assertSame('1,234.50 EUR', (string) self::eur(1234_5000));
    }

    public function testCurrencyTable(): void
    {
        self::assertTrue(Currencies::isSupported('CHF'));
        self::assertFalse(Currencies::isSupported('XYZ'));
        self::assertSame(0, Currencies::decimalPlaces('JPY'));
        self::assertSame(2, Currencies::decimalPlaces('XYZ'));
        self::assertCount(6, Currencies::all());
    }

    private static function eur(int $amount): Money
    {
        return new Money($amount, 'EUR');
    }
}

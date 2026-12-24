<?php

declare(strict_types=1);

namespace Bank\Tests\Unit\Domain;

use Bank\Domain\Date;
use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\TestCase;

final class DateTest extends TestCase
{
    public function testTheDateOfAMomentIsItsDayInUtc(): void
    {
        self::assertEquals(Date::of(2026, 6, 14), Date::ofMoment(new \DateTimeImmutable('2026-06-15T01:00:00+02:00')));
        self::assertEquals(Date::of(1970, 1, 1)->addDays(-1), Date::ofMoment(new \DateTimeImmutable('1969-12-31T23:00:00Z')));
        self::assertSame('9999-12-31', (string) Date::max());
    }

    #[DataProvider('moves')]
    public function testMonthsAndYearsEndOnTheLastDay(Date $moved, string $expected): void
    {
        self::assertSame($expected, (string) $moved);
    }

    /** @return iterable<array{Date, string}> */
    public static function moves(): iterable
    {
        yield [Date::of(2026, 1, 31)->addMonths(1), '2026-02-28'];
        yield [Date::of(2026, 6, 15)->addMonths(-13), '2025-05-15'];
        yield [Date::of(2024, 2, 29)->addYears(1), '2025-02-28'];
        yield [Date::of(2024, 2, 29)->addYears(-4), '2020-02-29'];
    }
}

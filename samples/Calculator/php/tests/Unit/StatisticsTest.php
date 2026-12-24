<?php

declare(strict_types=1);

namespace Calculator\Tests\Unit;

use Calculator\Statistics;
use Calculator\Tests\ExplainsMistakes;
use PHPUnit\Framework\TestCase;

final class StatisticsTest extends TestCase
{
    use ExplainsMistakes;

    public function testSumsAndAverages(): void
    {
        self::assertSame(10.0, Statistics::sum([1.0, 2.0, 3.0, 4.0]));
        self::assertSame(0.0, Statistics::sum([]));
        self::assertSame(2.5, Statistics::mean([1.0, 2.0, 3.0, 4.0]));
    }

    public function testTheMedianIsTheMiddleOrTheMeanOfTheTwoMiddleValues(): void
    {
        self::assertSame(3.0, Statistics::median([5.0, 3.0, 1.0]));
        self::assertSame(4.0, Statistics::median([9.0, 1.0, 3.0, 5.0]));
    }

    public function testMeasuresSpread(): void
    {
        $values = [2.0, 4.0, 4.0, 4.0, 5.0, 5.0, 7.0, 9.0];
        self::assertSame(4.0, Statistics::variance($values));
        self::assertSame(2.0, Statistics::standardDeviation($values));
    }

    public function testFindsTheEnds(): void
    {
        self::assertSame(-1.0, Statistics::smallest([2.0, -1.0, 4.0]));
        self::assertSame(4.0, Statistics::largest([2.0, 4.0, -1.0]));
    }

    public function testNeedsValues(): void
    {
        self::assertMistake(fn () => Statistics::mean([]));
        self::assertMistake(fn () => Statistics::median([]));
        self::assertMistake(fn () => Statistics::variance([]));
        self::assertMistake(fn () => Statistics::smallest([]));
        self::assertMistake(fn () => Statistics::largest([]));
    }
}

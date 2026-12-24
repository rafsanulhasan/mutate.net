<?php

declare(strict_types=1);

namespace Calculator\Tests\Unit;

use Calculator\Arithmetic;
use Calculator\Tests\ExplainsMistakes;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

final class ArithmeticTest extends TestCase
{
    use ExplainsMistakes;

    private const DELTA = 1e-12;

    public function testDivides(): void
    {
        self::assertSame(2.5, Arithmetic::divide(5, 2));
        self::assertMistake(fn () => Arithmetic::divide(5, 0), 'cannot divide by zero');
    }

    public function testTheRemainderHasTheSignOfTheDivisor(): void
    {
        self::assertSame(1.0, Arithmetic::modulo(7, 3));
        self::assertSame(-2.0, Arithmetic::modulo(7, -3));
        self::assertMistake(fn () => Arithmetic::modulo(7, 0));
    }

    public function testRaisesToAPower(): void
    {
        self::assertSame(1024.0, Arithmetic::power(2, 10));
        self::assertSame(0.0, Arithmetic::power(0, 2));
        self::assertSame(1.0, Arithmetic::power(0, 0));
        self::assertMistake(fn () => Arithmetic::power(0, -1), 'cannot divide by zero');
        self::assertMistake(fn () => Arithmetic::power(-8, 0.5), 'the power is not a real number');
    }

    public function testTakesRoots(): void
    {
        self::assertSame(3.0, Arithmetic::squareRoot(9));
        self::assertSame(0.0, Arithmetic::squareRoot(0));
        self::assertMistake(fn () => Arithmetic::squareRoot(-1));
    }

    public function testTakesLogarithms(): void
    {
        self::assertEqualsWithDelta(5.0, Arithmetic::logarithm(32, 2), self::DELTA);
        self::assertEqualsWithDelta(-1.0, Arithmetic::logarithm(2, 0.5), self::DELTA);
    }

    #[TestWith([0, 10])]
    #[TestWith([-1, 10])]
    #[TestWith([5, 0])]
    #[TestWith([5, -2])]
    #[TestWith([5, 1])]
    public function testSomeLogarithmsAreNotDefined(float $value, float $base): void
    {
        self::assertMistake(fn () => Arithmetic::logarithm($value, $base));
    }

    #[TestWith([0, 1])]
    #[TestWith([1, 1])]
    #[TestWith([5, 120])]
    #[TestWith([10, 3628800])]
    public function testTakesFactorials(float $value, float $expected): void
    {
        self::assertSame($expected, Arithmetic::factorial($value));
    }

    public function testTheFactorialNeedsAWholeNumberInRange(): void
    {
        self::assertFinite(Arithmetic::factorial(170));
        foreach ([171, -1, 2.5] as $value) {
            self::assertMistake(fn () => Arithmetic::factorial($value));
        }
    }

    #[TestWith([12, 18, 6])]
    #[TestWith([-12, 18, 6])]
    #[TestWith([17, 5, 1])]
    #[TestWith([0, 4, 4])]
    #[TestWith([4, 0, 4])]
    public function testFindsTheGreatestCommonDivisor(int $left, int $right, int $expected): void
    {
        self::assertSame($expected, Arithmetic::greatestCommonDivisor($left, $right));
    }

    #[TestWith([4, 6, 12])]
    #[TestWith([-4, 6, 12])]
    #[TestWith([0, 6, 0])]
    #[TestWith([6, 0, 0])]
    public function testFindsTheLeastCommonMultiple(int $left, int $right, int $expected): void
    {
        self::assertSame($expected, Arithmetic::leastCommonMultiple($left, $right));
    }

    #[TestWith([2.5, 0, 3])]
    #[TestWith([-2.5, 0, -3])]
    #[TestWith([2.4, 0, 2])]
    #[TestWith([1.25, 1, 1.3])]
    #[TestWith([1234.5678, 2, 1234.57])]
    #[TestWith([0, 3, 0])]
    public function testRoundsHalfAwayFromZero(float $value, int $digits, float $expected): void
    {
        self::assertEqualsWithDelta($expected, Arithmetic::round($value, $digits), self::DELTA);
    }

    public function testRoundsTo0To15Digits(): void
    {
        self::assertSame(1.0, Arithmetic::round(1, 15));
        self::assertMistake(fn () => Arithmetic::round(1, -1));
        self::assertMistake(fn () => Arithmetic::round(1, 16));
    }

    #[TestWith([-3, false])]
    #[TestWith([1, false])]
    #[TestWith([2, true])]
    #[TestWith([3, true])]
    #[TestWith([4, false])]
    #[TestWith([9, false])]
    #[TestWith([97, true])]
    public function testKnowsPrimes(int $value, bool $expected): void
    {
        self::assertSame($expected, Arithmetic::isPrime($value));
    }
}

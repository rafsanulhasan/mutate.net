<?php

declare(strict_types=1);

namespace Calculator\Tests;

use Calculator\Calculator;
use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\Attributes\Depends;
use PHPUnit\Framework\Attributes\Group;
use PHPUnit\Framework\TestCase;

final class CalculatorTest extends TestCase
{
    private Calculator $calculator;

    protected function setUp(): void
    {
        $this->calculator = new Calculator();
    }

    public function testAdds(): int
    {
        self::assertSame(5, $this->calculator->add(2, 3));
        self::assertSame(['add'], $this->calculator->log());
        return 5;
    }

    #[Depends('testAdds')]
    public function testKnowsKinds(int $five): void
    {
        self::assertSame('small', $this->calculator->kind($five));
        self::assertSame('large', $this->calculator->kind(500));
        self::assertSame('text', $this->calculator->kind('5'));
    }

    public static function powers(): iterable
    {
        yield 'cube' => [2, 3, 8];
        yield 'none' => [7, 0, 1];
    }

    #[DataProvider('powers')]
    public function testRaises(int $value, int $exponent, int $expected): void
    {
        self::assertSame($expected, $this->calculator->power($value, $exponent));
    }

    public function testNames(): void
    {
        self::assertSame('none:nobody', $this->calculator->name(null));
        self::assertSame('ann:Ann', $this->calculator->name('ann', ['ann' => 'Ann']));
    }

    #[Group('slow')]
    public function testSums(): void
    {
        self::assertSame(3, $this->calculator->sum([1, 2]));
        self::assertGreaterThan(0, $this->calculator->mode());
        $this->expectException(\InvalidArgumentException::class);
        $this->calculator->sum([-1]);
    }
}

<?php

declare(strict_types=1);

namespace Calculator\Tests\Unit;

use Calculator\NumberBases;
use Calculator\Tests\ExplainsMistakes;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

final class NumberBasesTest extends TestCase
{
    use ExplainsMistakes;

    #[TestWith([10, 2, '1010'])]
    #[TestWith([255, 16, 'FF'])]
    #[TestWith([-255, 16, '-FF'])]
    #[TestWith([35, 36, 'Z'])]
    #[TestWith([0, 2, '0'])]
    public function testFormatsAndParses(int $value, int $base, string $text): void
    {
        self::assertSame($text, NumberBases::format($value, $base));
        self::assertSame($value, NumberBases::parse($text, $base));
    }

    public function testParsesLowerCase(): void
    {
        self::assertSame(255, NumberBases::parse('ff', 16));
    }

    #[TestWith(['', 10, 'a number needs digits'])]
    #[TestWith(['-', 10, 'a number needs digits'])]
    #[TestWith(['12', 2, "'2' is not a digit in base 2"])]
    #[TestWith(['1?', 10, "'?' is not a digit in base 10"])]
    #[TestWith(['1', 1, 'the base must be 2 to 36'])]
    #[TestWith(['1', 37, 'the base must be 2 to 36'])]
    public function testRejectsOtherText(string $text, int $base, string $message): void
    {
        self::assertMistake(fn () => NumberBases::parse($text, $base), $message);
    }

    public function testFormatsInBase2To36Only(): void
    {
        self::assertMistake(fn () => NumberBases::format(1, 1));
        self::assertMistake(fn () => NumberBases::format(1, 37));
    }
}

<?php

declare(strict_types=1);

namespace Calculator\Tests\Integration;

use Calculator\HistoryEntry;
use Calculator\NumberBases;
use Calculator\Session;
use Calculator\Tests\ExplainsMistakes;
use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\TestCase;

/**
 * Whole worksheets typed into one calculator, line by line, the way its user does. They go through the tokenizer, the
 * parser, the functions and the arithmetic together, and check what the user reads when a line is wrong.
 */
final class WorksheetTest extends TestCase
{
    use ExplainsMistakes;

    private Session $session;

    protected function setUp(): void
    {
        $this->session = new Session();
    }

    public function testARightTriangle(): void
    {
        self::assertSame(
            [3.0, 4.0, 5.0, 1.0, 0.5403023058681398, -10.0],
            $this->type('a = 3', 'b = 4', 'c = sqrt(a ^ 2 + b ^ 2)', 'round(sin(1) ^ 2 + cos(1) ^ 2, 12)', 'cos(1)', 'c * +-2'),
        );
    }

    public function testALoanOf1000Over3Years(): void
    {
        $this->type('rate = 0.069 / 12', 'growth = (1 + rate) ^ 36', 'payment = round(1000 * rate * growth / (growth - 1), 2)');
        self::assertSame(30.83, $this->session->answer());
        $this->session->memoryAdd();
        self::assertSame(109.88, $this->session->evaluate('round(payment * 36 - 1000, 2)'));
        self::assertSame(30.83, $this->session->memoryRecall());
        self::assertCount(4, $this->session->history());
    }

    public function testCirclesAndGrowthUseTheConstants(): void
    {
        self::assertSame([2.0, 12.57, 7.39], $this->type('A = 2', 'round(pi * A ^ 2, 2)', 'round(e ^ A, 2)'));
    }

    public function testNumbersInOtherBases(): void
    {
        $answer = (int) $this->session->evaluate('2 ^ 8 - 1');
        self::assertSame('11111111', NumberBases::format($answer, 2));
        self::assertSame('FF', NumberBases::format($answer, 16));
        self::assertSame($this->session->answer(), (float) NumberBases::parse('ff', 16));
    }

    public function testWholeNumbers(): void
    {
        self::assertSame(
            [0.0, 0.0, 0.0, 7.0, 12.0, 120.0],
            $this->type('lcm(0, 0)', 'lcm(0, 5)', 'lcm(5, 0)', 'gcd(0, 7)', 'lcm(-4, 6)', '5!'),
        );
    }

    #[DataProvider('mistakes')]
    public function testAMistakeIsExplainedAndLeavesTheWorksheetAsItWas(string $line, string $message): void
    {
        $this->session->evaluate('x = 5');
        self::assertMistake(fn () => $this->session->evaluate($line), $message);
        self::assertMistake(fn () => $this->session->evaluate("x = {$line}"));

        self::assertSame(5.0, $this->session->answer());
        self::assertSame(5.0, $this->session->evaluate('x'));
        self::assertEquals([new HistoryEntry('x = 5', 5.0), new HistoryEntry('x', 5.0)], $this->session->history());
    }

    /** @return iterable<array{string, string}> */
    public static function mistakes(): iterable
    {
        yield ['sqrt(-1)', 'the root of a negative number is not real'];
        yield ['ln(0)', 'the logarithm is not defined'];
        yield ['log(2, 1)', 'the logarithm is not defined'];
        yield ['(-1)!', 'the factorial needs a whole number from 0 to 170'];
        yield ['171!', 'the factorial needs a whole number from 0 to 170'];
        yield ['2.5!', 'the factorial needs a whole number from 0 to 170'];
        yield ['(-8) ^ 0.5', 'the power is not a real number'];
        yield ['round(1, 16)', 'round to 0 to 15 digits'];
        yield ['round(1, -1)', 'round to 0 to 15 digits'];
        yield ['round(1, 2, 3)', "wrong number of arguments for 'round'"];
        yield ['round()', "wrong number of arguments for 'round'"];
        yield ['log()', "wrong number of arguments for 'log'"];
        yield ['lcm(1)', "wrong number of arguments for 'lcm'"];
        yield ['lcm(1, 2, 3)', "wrong number of arguments for 'lcm'"];
        yield ['gcd(1, 2, 3)', "wrong number of arguments for 'gcd'"];
        yield ['mean()', 'at least one value is needed'];
        yield ['min()', 'at least one value is needed'];
        yield ['max()', 'at least one value is needed'];
        yield ['median()', 'at least one value is needed'];
        yield ['stdev()', 'at least one value is needed'];
        yield ['1.2.3', "'1.2.3' is not a number"];
        yield ['2 $ 3', "unexpected '$' at 2"];
    }

    /** @return list<float> */
    private function type(string ...$lines): array
    {
        return array_map($this->session->evaluate(...), $lines);
    }
}

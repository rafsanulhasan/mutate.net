<?php

declare(strict_types=1);

namespace Calculator\Tests\Unit;

use Calculator\Parser;
use Calculator\Tests\ExplainsMistakes;
use Calculator\Tokenizer;
use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\TestCase;

final class ExpressionTest extends TestCase
{
    use ExplainsMistakes;

    #[DataProvider('expressions')]
    #[DataProvider('functionCalls')]
    public function testWorksOut(string $expression, float $expected): void
    {
        self::assertEqualsWithDelta($expected, self::workOut($expression), 1e-12);
    }

    /** @return iterable<array{string, float|int}> */
    public static function expressions(): iterable
    {
        yield ['1 + 2', 3];
        yield ['7 - 2 - 1', 4];
        yield ['2 + 3 * 4', 14];
        yield ['(2 + 3) * 4', 20];
        yield ['12 / 4 / 3', 1];
        yield ['7 % 4', 3];
        yield ['-7 % 4', 1];
        yield ['-3 + 5', 2];
        yield ['+3', 3];
        yield ['--3', 3];
        yield ['2 ^ 3 ^ 2', 512];
        yield ['-2 ^ 2', -4];
        yield ['2 ^ -1', 0.5];
        yield ['3! + 1', 7];
        yield ['3!!', 720];
        yield ['2 * pi', 6.283185307179586];
    }

    /** @return iterable<array{string, float|int}> */
    public static function functionCalls(): iterable
    {
        yield ['sqrt(16)', 4];
        yield ['abs(-3)', 3];
        yield ['sin(0)', 0];
        yield ['cos(0)', 1];
        yield ['tan(0)', 0];
        yield ['sin(1)', 0.8414709848078965];
        yield ['tan(1)', 1.5574077246549023];
        yield ['ln(e)', 1];
        yield ['log(1000)', 3];
        yield ['log(8, 2)', 3];
        yield ['round(2.5)', 3];
        yield ['round(2.345, 1)', 2.3];
        yield ['gcd(12, 18)', 6];
        yield ['lcm(4, 6)', 12];
        yield ['sum()', 0];
        yield ['sum(1, 2, 3)', 6];
        yield ['mean(1, 2, 6)', 3];
        yield ['median(5, 1, 3)', 3];
        yield ['stdev(2, 4, 4, 4, 5, 5, 7, 9)', 2];
        yield ['min(3, 1, 2)', 1];
        yield ['max(1, 3, 2)', 3];
    }

    #[DataProvider('mistakes')]
    public function testExplainsWhatIsWrong(string $expression, string $message): void
    {
        self::assertMistake(fn () => self::workOut($expression), $message);
    }

    /** @return iterable<array{string, string}> */
    public static function mistakes(): iterable
    {
        yield ['', 'the expression is not complete'];
        yield ['1 +', 'the expression is not complete'];
        yield ['1 2', "unexpected '2' at 2"];
        yield ['* 2', "unexpected '*' at 0"];
        yield ['(1 + 2', "expected ')' at 6"];
        yield ['sum(1, 2', "expected ')' at 8"];
        yield ['nope', "unknown name 'nope'"];
        yield ['nope(1)', "unknown function 'nope'"];
        yield ['sqrt(1, 2)', "wrong number of arguments for 'sqrt'"];
        yield ['sqrt()', "wrong number of arguments for 'sqrt'"];
        yield ['log(1, 2, 3)', "wrong number of arguments for 'log'"];
        yield ['gcd(1)', "wrong number of arguments for 'gcd'"];
        yield ['1 / 0', 'cannot divide by zero'];
        yield ['1 % 0', 'cannot divide by zero'];
    }

    /** Sends an expression through the tokenizer and the parser, without a session around them. */
    private static function workOut(string $expression): float
    {
        return (new Parser(Tokenizer::tokenize($expression), ['pi' => M_PI, 'e' => M_E]))->evaluate();
    }
}

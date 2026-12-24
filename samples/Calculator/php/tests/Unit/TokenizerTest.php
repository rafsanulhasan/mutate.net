<?php

declare(strict_types=1);

namespace Calculator\Tests\Unit;

use Calculator\Tests\ExplainsMistakes;
use Calculator\Token;
use Calculator\Tokenizer;
use Calculator\TokenKind;
use PHPUnit\Framework\Attributes\TestWith;
use PHPUnit\Framework\TestCase;

final class TokenizerTest extends TestCase
{
    use ExplainsMistakes;

    #[TestWith(['7', 7])]
    #[TestWith(['12.5', 12.5])]
    #[TestWith(['.5', 0.5])]
    #[TestWith(['2e3', 2000])]
    #[TestWith(['25e-1', 2.5])]
    #[TestWith(['1e+2', 100])]
    #[TestWith(['90', 90])]
    public function testReadsANumber(string $text, float $value): void
    {
        $expected = [
            new Token(TokenKind::Number, $text, $value, 0),
            new Token(TokenKind::End, '', 0.0, strlen($text)),
        ];
        self::assertEquals($expected, Tokenizer::tokenize($text));
    }

    public function testSplitsNamesNumbersAndSymbols(): void
    {
        $tokens = Tokenizer::tokenize("x_1 +\t2*Zz(a9)");
        self::assertSame(['x_1', '+', '2', '*', 'Zz', '(', 'a9', ')', ''], array_column($tokens, 'text'));
        self::assertSame([0, 4, 6, 7, 8, 10, 11, 13, 14], array_column($tokens, 'position'));
        self::assertSame(TokenKind::Name, $tokens[0]->kind);
        self::assertSame(TokenKind::Symbol, $tokens[1]->kind);
    }

    public function testAnEWithoutDigitsIsAName(): void
    {
        self::assertSame(['2', 'e', ''], array_column(Tokenizer::tokenize('2e'), 'text'));
        self::assertSame(['2', 'e', '+', ''], array_column(Tokenizer::tokenize('2e+'), 'text'));
    }

    #[TestWith(['1.2.3', "'1.2.3' is not a number"])]
    #[TestWith(['.', "'.' is not a number"])]
    #[TestWith(['1 # 2', "unexpected '#' at 2"])]
    public function testRejectsWhatItDoesNotKnow(string $text, string $message): void
    {
        self::assertMistake(fn () => Tokenizer::tokenize($text), $message);
    }
}

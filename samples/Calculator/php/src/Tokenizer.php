<?php

declare(strict_types=1);

namespace Calculator;

/** Splits an expression into numbers, names and symbols, with an end token after them. */
final class Tokenizer
{
    private const SYMBOLS = '+-*/%^!(),=';

    /** @return non-empty-list<Token> */
    public static function tokenize(string $text): array
    {
        $tokens = [];
        $position = 0;
        while ($position < strlen($text)) {
            $c = $text[$position];
            if ($c === ' ' || $c === "\t") {
                $position++;
            } elseif (self::isDigit($c) || $c === '.') {
                $end = self::numberEnd($text, $position);
                $number = substr($text, $position, $end - $position);
                if (!is_numeric($number)) {
                    throw new CalculatorException("'{$number}' is not a number");
                }

                $tokens[] = new Token(TokenKind::Number, $number, (float) $number, $position);
                $position = $end;
            } elseif (self::isLetter($c)) {
                $end = $position + 1;
                while ($end < strlen($text) && (self::isLetter($text[$end]) || self::isDigit($text[$end]))) {
                    $end++;
                }

                $tokens[] = new Token(TokenKind::Name, substr($text, $position, $end - $position), 0.0, $position);
                $position = $end;
            } elseif (str_contains(self::SYMBOLS, $c)) {
                $tokens[] = new Token(TokenKind::Symbol, $c, 0.0, $position);
                $position++;
            } else {
                $unknown = mb_substr(substr($text, $position), 0, 1);
                throw new CalculatorException("unexpected '{$unknown}' at {$position}");
            }
        }

        $tokens[] = new Token(TokenKind::End, '', 0.0, strlen($text));

        return $tokens;
    }

    /** The end of digits, an optional fraction and an optional exponent ("12.5e-3"). */
    private static function numberEnd(string $text, int $start): int
    {
        $end = $start;
        while ($end < strlen($text) && (self::isDigit($text[$end]) || $text[$end] === '.')) {
            $end++;
        }

        if ($end < strlen($text) && $text[$end] === 'e') {
            $exponent = $end + 1;
            if ($exponent < strlen($text) && ($text[$exponent] === '+' || $text[$exponent] === '-')) {
                $exponent++;
            }

            if ($exponent < strlen($text) && self::isDigit($text[$exponent])) {
                $end = $exponent;
                while ($end < strlen($text) && self::isDigit($text[$end])) {
                    $end++;
                }
            }
        }

        return $end;
    }

    private static function isDigit(string $c): bool
    {
        return $c >= '0' && $c <= '9';
    }

    private static function isLetter(string $c): bool
    {
        return ($c >= 'a' && $c <= 'z') || ($c >= 'A' && $c <= 'Z') || $c === '_';
    }
}

<?php

declare(strict_types=1);

namespace Calculator;

/**
 * Works out an expression by recursive descent. From loose to tight: + and -, then * / %, then a sign,
 * then ^ (right to left), then !.
 */
final class Parser
{
    private int $next = 0;

    /**
     * @param non-empty-list<Token> $tokens    tokens that end with an end token
     * @param array<string, float>  $variables
     */
    public function __construct(private readonly array $tokens, private readonly array $variables)
    {
    }

    /** Works out the whole expression. */
    public function evaluate(): float
    {
        $value = $this->sum();
        $token = $this->current();
        if ($token->kind !== TokenKind::End) {
            throw new CalculatorException("unexpected '{$token->text}' at {$token->position}");
        }

        return $value;
    }

    private function current(): Token
    {
        return $this->tokens[$this->next];
    }

    private function sum(): float
    {
        $value = $this->product();
        while (true) {
            if ($this->accept('+')) {
                $value += $this->product();
            } elseif ($this->accept('-')) {
                $value -= $this->product();
            } else {
                return $value;
            }
        }
    }

    private function product(): float
    {
        $value = $this->signed();
        while (true) {
            if ($this->accept('*')) {
                $value *= $this->signed();
            } elseif ($this->accept('/')) {
                $value = Arithmetic::divide($value, $this->signed());
            } elseif ($this->accept('%')) {
                $value = Arithmetic::modulo($value, $this->signed());
            } else {
                return $value;
            }
        }
    }

    private function signed(): float
    {
        return match (true) {
            $this->accept('-') => -$this->signed(),
            $this->accept('+') => $this->signed(),
            default => $this->power(),
        };
    }

    private function power(): float
    {
        $value = $this->postfix();

        return $this->accept('^') ? Arithmetic::power($value, $this->signed()) : $value;
    }

    private function postfix(): float
    {
        $value = $this->primary();
        while ($this->accept('!')) {
            $value = Arithmetic::factorial($value);
        }

        return $value;
    }

    private function primary(): float
    {
        $token = $this->current();
        if ($token->kind === TokenKind::Number) {
            $this->next++;

            return $token->value;
        }

        if ($token->kind === TokenKind::Name) {
            $this->next++;

            return $this->accept('(') ? Functions::call($token->text, $this->arguments()) : $this->variable($token->text);
        }

        if ($this->accept('(')) {
            $value = $this->sum();
            $this->expect(')');

            return $value;
        }

        throw new CalculatorException(
            $token->kind === TokenKind::End ? 'the expression is not complete' : "unexpected '{$token->text}' at {$token->position}",
        );
    }

    /** @return list<float> */
    private function arguments(): array
    {
        if ($this->accept(')')) {
            return [];
        }

        $arguments = [];
        do {
            $arguments[] = $this->sum();
        } while ($this->accept(','));

        $this->expect(')');

        return $arguments;
    }

    private function variable(string $name): float
    {
        return $this->variables[$name] ?? throw new CalculatorException("unknown name '{$name}'");
    }

    private function accept(string $symbol): bool
    {
        $token = $this->current();
        if ($token->kind === TokenKind::Symbol && $token->text === $symbol) {
            $this->next++;

            return true;
        }

        return false;
    }

    private function expect(string $symbol): void
    {
        if (!$this->accept($symbol)) {
            throw new CalculatorException("expected '{$symbol}' at {$this->current()->position}");
        }
    }
}

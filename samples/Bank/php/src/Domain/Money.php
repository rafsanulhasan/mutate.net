<?php

declare(strict_types=1);

namespace Bank\Domain;

/**
 * An amount in one currency, in ten-thousandths, as a SQL money column holds it: enough for an amount not yet rounded
 * to its currency. 2_3450 is 2.345.
 */
final readonly class Money implements \Stringable
{
    private const PLACES = 4;

    public function __construct(public int $amount, public string $currency)
    {
    }

    public static function zero(string $currency): self
    {
        return new self(0, $currency);
    }

    public function isZero(): bool
    {
        return $this->amount === 0;
    }

    public function isNegative(): bool
    {
        return $this->amount < 0;
    }

    public function add(self $other): self
    {
        $this->ensureSameCurrency($other);

        return new self($this->amount + $other->amount, $this->currency);
    }

    public function subtract(self $other): self
    {
        $this->ensureSameCurrency($other);

        return new self($this->amount - $other->amount, $this->currency);
    }

    public function isMoreThan(self $other): bool
    {
        $this->ensureSameCurrency($other);

        return $this->amount > $other->amount;
    }

    public function isLessThan(self $other): bool
    {
        $this->ensureSameCurrency($other);

        return $this->amount < $other->amount;
    }

    public function isAtLeast(self $other): bool
    {
        return !$this->isLessThan($other);
    }

    public function isAtMost(self $other): bool
    {
        return !$this->isMoreThan($other);
    }

    /** Multiplies by a rate, to the nearest ten-thousandth. */
    public function multiply(int $rate): self
    {
        return new self(FixedPoint::divide($this->amount * $rate, Rate::SCALE), $this->currency);
    }

    /** Rounds half to even, to the places of the currency. */
    public function round(): self
    {
        $unit = 10 ** (self::PLACES - Currencies::decimalPlaces($this->currency));

        return new self(FixedPoint::divide($this->amount, $unit) * $unit, $this->currency);
    }

    public function negate(): self
    {
        return new self(-$this->amount, $this->currency);
    }

    public function abs(): self
    {
        return $this->isNegative() ? $this->negate() : $this;
    }

    /** Writes "1,234.50 EUR". */
    public function __toString(): string
    {
        $places = Currencies::decimalPlaces($this->currency);
        $shown = FixedPoint::divideForDisplay($this->amount, 10 ** (self::PLACES - $places));

        return FixedPoint::groupThousands(FixedPoint::format($shown, $places)) . ' ' . $this->currency;
    }

    private function ensureSameCurrency(self $other): void
    {
        if ($this->currency !== $other->currency) {
            throw new CurrencyMismatchException($this->currency, $other->currency);
        }
    }
}

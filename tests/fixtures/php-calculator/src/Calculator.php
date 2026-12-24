<?php

declare(strict_types=1);

namespace Calculator;

final class Calculator
{
    private const LIMIT = 10 * 10;

    /** @var list<string> */
    private array $log = [];

    public function add(int $a, int $b): int
    {
        $this->log[] = 'add';
        return $a + $b;
    }

    public function power(int $value, int $exponent): int
    {
        $result = 1;
        for ($i = 0; $i < $exponent; $i++) {
            $result *= $value;
        }

        return $result;
    }

    public function name(?string $name, array $names = []): string
    {
        $found = $names[$name] ?? 'nobody';
        return trim($name ?: 'none') . ':' . $found;
    }

    public function kind(int|string $value): string
    {
        return match (true) {
            is_string($value) => 'text',
            $value > self::LIMIT => 'large',
            default => 'small',
        };
    }

    public function mode(): int
    {
        return 0755 & 0x1F8;
    }

    /** @param iterable<int> $values */
    public function sum(iterable $values): int
    {
        $total = 0;
        foreach ($values as $value) {
            if ($value < 0) {
                throw new \InvalidArgumentException("negative: {$value}");
            }

            $total += $value;
        }

        return $total;
    }

    /** @return list<string> */
    public function log(): array
    {
        return $this->log;
    }

    public function unused(bool $flag): bool
    {
        return !$flag;
    }
}

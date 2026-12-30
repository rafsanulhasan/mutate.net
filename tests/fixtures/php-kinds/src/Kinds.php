<?php

declare(strict_types=1);

namespace Kinds;

use InvalidArgumentException;
use LogicException;
use RuntimeException;

/** One piece of code for each kind of mutant that only PHP has. */
final class Kinds
{
    /** @var list<string> */
    public array $log = [];

    public function logic(bool $a, bool $b, int $c): string
    {
        $either = ($a or $b);
        $both = ($a and $b);
        $large = $a && $c > 10;
        return implode(',', [(int) $either, (int) $both, (int) $large, (int) ($a || !$b)]);
    }

    public function loose(mixed $value): bool
    {
        return $value == 1;
    }

    public function isShape(mixed $value): bool
    {
        $is = $value instanceof Shape;
        return $is;
    }

    public function join(string $first, ?string $second = null): string
    {
        return $first . '-' . ($second ?? 'none') . ($second ?: 'empty');
    }

    /** @param list<int> $more */
    public function lists(array $more): array
    {
        $all = [0, ...$more, 9];
        return ['all' => $all, 'copy' => [...$more], 'sum' => $this->total($more)];
    }

    /** @param list<int> $values */
    private function total(array $values, float $start = 0.0): float
    {
        static $calls = 1;
        $calls++;
        foreach ($values as $value) {
            $start += $value;
        }

        return $start;
    }

    public function size(int $value): string
    {
        return match (true) {
            $value < 0, $value === 1000 => 'odd',
            $value > 100 => 'large',
            $value > 10 => 'middle',
            default => 'small',
        };
    }

    public function day(string $day): string
    {
        switch ($day) {
            case 'sat':
            case 'sun':
                $kind = 'weekend';
                break;
            case 'fri':
                $kind = 'nearly';
                break;
            default:
                $kind = 'work';
        }

        return $kind;
    }

    public function guarded(string $what): string
    {
        try {
            $this->fail($what);
            $result = 'fine';
        } catch (InvalidArgumentException | LogicException $e) {
            $result = 'wrong: ' . $e->getMessage();
        } catch (RuntimeException) {
            $result = 'broken';
        } finally {
            $this->log[] = $what;
        }

        return $result;
    }

    public function always(string $what): void
    {
        try {
            $this->fail($what);
        } finally {
            $this->log[] = 'after ' . $what;
        }
    }

    private function fail(string $what): void
    {
        match ($what) {
            'argument' => throw new InvalidArgumentException('argument'),
            'logic' => throw new LogicException('logic'),
            'runtime' => throw new RuntimeException('runtime'),
            default => null,
        };
    }

    public function needed(?string $value): string
    {
        return $value ?? throw new InvalidArgumentException('missing');
    }

    public function innerName(?Shape $shape): ?string
    {
        return $shape?->inner?->describe('', 1);
    }

    public function renamed(Settings $settings): Settings
    {
        $copy = clone $settings;
        $copy->name = 'copy';
        return $copy;
    }

    /** @return iterable<string, int> */
    public function pairs(int $most): iterable
    {
        for ($i = 0; $i < $most; $i++) {
            if ($i === 2) {
                continue;
            }

            yield 'k' . $i => $i;
        }
    }

    /** @return list<int> */
    public function grid(): array
    {
        $found = [];
        foreach ([1, 2, 3] as $row) {
            foreach ([1, 2, 3] as $column) {
                if ($column === 2 && $row === 1) {
                    continue 2;
                }

                if ($row === 3) {
                    break 2;
                }

                $found[] = $row * 10 + $column;
            }
        }

        return $found;
    }

    public function code(string $text): ?string
    {
        return preg_match('/^([a-z]+)$/i', $text, $matches) === 1 ? $matches[1] : null;
    }

    public function has(string $part, string $text): bool
    {
        return preg_match('/' . preg_quote($part, '/') . '/', $text) === 1;
    }

    public function rounded(float $value): float
    {
        return round($value, 1);
    }

    /** @param list<int> $values */
    public function tidy(array $values): array
    {
        return array_values(array_unique(array_filter($values, fn (int $value, int $least = 1): bool => $value >= $least)));
    }

    public function text(Settings $settings): string
    {
        return "name: {$settings->named('x', 3)}" . trim(' ' . $settings->name . ' ');
    }
}

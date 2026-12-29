<?php

declare(strict_types=1);

namespace Kinds;

/** Methods that others call, override or hand on. */
abstract class Shape implements \Countable
{
    private static int $made = 0;

    public function __construct(protected string $name = 'shape', public ?Shape $inner = null)
    {
        self::$made++;
    }

    public static function made(): int
    {
        return self::$made;
    }

    abstract protected function sides(): int;

    public function count(): int
    {
        return $this->sides();
    }

    public function describe(string $before = 'a ', int $times = 2): string
    {
        return str_repeat($before, $times) . $this->label();
    }

    protected function label(): string
    {
        return strtoupper($this->name);
    }

    protected function secret(): string
    {
        return 'hidden';
    }

    /** Only called from inside. */
    public function both(): string
    {
        return $this->alone() . $this->secret();
    }

    public function alone(): string
    {
        return 'alone';
    }

    /** @return list<string> */
    public function handed(): array
    {
        return array_map($this->given(...), ['x', 'y']);
    }

    public function given(string $value): string
    {
        return $value . '!';
    }
}

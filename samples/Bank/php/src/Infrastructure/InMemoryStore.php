<?php

declare(strict_types=1);

namespace Bank\Infrastructure;

/**
 * An in-memory table with an optional simulated latency. It lists its items in the order they were first put.
 *
 * @template T of object
 */
final class InMemoryStore
{
    private const MICROSECONDS = 1000;

    /** @var array<string, T> */
    private array $items = [];

    public function __construct(private readonly Options $options)
    {
    }

    /** @return T|null */
    public function find(string $id): ?object
    {
        $this->delay();

        return $this->items[$id] ?? null;
    }

    /** @param T $item */
    public function put(string $id, object $item): void
    {
        $this->delay();
        $this->items[$id] = $item;
    }

    /**
     * @param \Closure(T): bool $matches
     *
     * @return list<T>
     */
    public function where(\Closure $matches): array
    {
        $this->delay();

        return array_values(array_filter($this->items, $matches));
    }

    /** @return list<T> */
    public function all(): array
    {
        return $this->where(fn (): bool => true);
    }

    private function delay(): void
    {
        if ($this->options->latency > 0) {
            usleep($this->options->latency * self::MICROSECONDS);
        }
    }
}

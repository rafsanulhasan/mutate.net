<?php

declare(strict_types=1);

namespace Bank\Infrastructure;

/** How the in-memory infrastructure behaves. */
final readonly class Options
{
    /**
     * @param int                     $latency  a delay in milliseconds on every repository call, standing in for a database round trip
     * @param \DateTimeImmutable|null $fixedNow the fixed "now" of the clock; null uses the system clock
     */
    public function __construct(public int $latency = 0, public ?\DateTimeImmutable $fixedNow = null)
    {
    }
}

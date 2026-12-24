<?php

declare(strict_types=1);

namespace Bank\Infrastructure;

use Bank\Application\Clock;
use Bank\Domain\Date;

/** The system clock, or a fixed one. */
final readonly class SystemClock implements Clock
{
    public function __construct(private Options $options)
    {
    }

    public function now(): \DateTimeImmutable
    {
        return $this->options->fixedNow ?? new \DateTimeImmutable('now', new \DateTimeZone('UTC'));
    }

    public function today(): Date
    {
        return Date::ofMoment($this->now());
    }
}

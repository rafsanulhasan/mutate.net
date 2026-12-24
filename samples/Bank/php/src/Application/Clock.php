<?php

declare(strict_types=1);

namespace Bank\Application;

use Bank\Domain\Date;

/** Tells the time. */
interface Clock
{
    public function now(): \DateTimeImmutable;

    /** The day on the clock, in UTC. */
    public function today(): Date;
}

<?php

declare(strict_types=1);

namespace Bank\Application;

/** The signals a scoring product weighs. */
final readonly class RiskSignals
{
    public function __construct(
        public int $amount,
        public bool $countryMismatch = false,
        public bool $newDevice = false,
        public int $recentAttempts = 0,
        public int $accountAgeDays = 0,
    ) {
    }
}

<?php

declare(strict_types=1);

namespace Bank\Application\Fraud;

use Bank\Application\Decision;
use Bank\Application\RiskSignals;
use Bank\Domain\FixedPoint;
use Bank\Domain\Rate;

/** Works out the risk score and charges of the Fraud product. */
final class FraudCalculator
{
    public const HIGH_AMOUNT = 5_000_00;
    public const MEDIUM_AMOUNT = 1_000_00;
    public const REVIEW_AT = 35;
    public const BLOCK_AT = 65;
    public const FEE_RATE = 0; // 0.00 %
    public const MINIMUM_FEE = 0;
    public const MAXIMUM_FEE = 0;
    public const INTERNATIONAL_SURCHARGE = 0;

    /** Weighs the signals, from 0 to 100. */
    public function score(RiskSignals $signals): int
    {
        $score = 0;
        if ($signals->amount > self::HIGH_AMOUNT) {
            $score += 30;
        } elseif ($signals->amount > self::MEDIUM_AMOUNT) {
            $score += 15;
        }

        if ($signals->countryMismatch) {
            $score += 25;
        }

        if ($signals->newDevice) {
            $score += 10;
        }

        $score += min($signals->recentAttempts * 5, 20);
        if ($signals->accountAgeDays < 30) {
            $score += 15;
        }

        return min(max($score, 0), 100);
    }

    /** Compares a score with the thresholds. */
    public function decide(int $score): Decision
    {
        return match (true) {
            $score >= self::BLOCK_AT => Decision::Block,
            $score >= self::REVIEW_AT => Decision::Review,
            default => Decision::Approve,
        };
    }

    /** The fee has a floor, a surcharge across borders and a cap. */
    public function fee(int $amount, bool $international): int
    {
        $fee = max(self::MINIMUM_FEE, FixedPoint::divide($amount * self::FEE_RATE, Rate::SCALE));
        if ($international) {
            $fee += self::INTERNATIONAL_SURCHARGE;
        }

        return min($fee, self::MAXIMUM_FEE);
    }

    /**
     * Counts the decisions over a batch, by their name.
     *
     * @param list<RiskSignals> $batch
     *
     * @return array<string, int>
     */
    public function summarize(array $batch): array
    {
        $counts = [];
        foreach ($batch as $signals) {
            $decision = $this->decide($this->score($signals))->name;
            $counts[$decision] = ($counts[$decision] ?? 0) + 1;
        }

        return $counts;
    }
}

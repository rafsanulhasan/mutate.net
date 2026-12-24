<?php

declare(strict_types=1);

namespace Bank\Application\PersonalLoan;

use Bank\Domain\FixedPoint;
use Bank\Domain\Rate;
use Bank\Domain\RiskRating;

/** Works out the pricing and affordability of the Personal Loan product. */
final class PersonalLoanCalculator
{
    public const BASE_APR = 69_000; // 6.90 %
    public const MIN_APR = 45_000; // 4.50 %
    public const MAX_APR = 160_000; // 16.00 %
    public const LONG_TERM_MONTHS = 60;
    public const MAX_DEBT_RATIO = 250_000; // 25.00 %

    /** The yearly rate adds margins for the risk and a long term, within bounds. */
    public function apr(RiskRating $risk, int $months): int
    {
        $apr = self::BASE_APR + match ($risk) {
            RiskRating::Low => 0,
            RiskRating::Medium => 15_000, // 1.50 %
            RiskRating::High => 40_000, // 4.00 %
            RiskRating::Prohibited => 80_000, // 8.00 %
        };
        if ($months > self::LONG_TERM_MONTHS) {
            $apr += 5_000; // 0.50 %
        }

        return min(max($apr, self::MIN_APR), self::MAX_APR);
    }

    /** The level payment that pays off the principal, rounded to cents. */
    public function monthlyPayment(int $principal, int $months, int $annualRate): int
    {
        if ($principal <= 0 || $months <= 0) {
            return 0;
        }

        if ($annualRate === 0) {
            return FixedPoint::divide($principal, $months);
        }

        // The annuity factor is no exact number of anything, so it is the one figure in floating point.
        $r = $annualRate / Rate::SCALE / 12;
        $factor = 1.0;
        for ($i = 0; $i < $months; $i++) {
            $factor *= 1 + $r;
        }

        return (int) round($principal * $r * $factor / ($factor - 1), 0, PHP_ROUND_HALF_EVEN);
    }

    /** What the loan costs over its term. */
    public function totalInterest(int $principal, int $months, int $annualRate): int
    {
        return $this->monthlyPayment($principal, $months, $annualRate) * $months - $principal;
    }

    /** Compares the payment with the income. It multiplies out payment / income <= MAX_DEBT_RATIO, to be exact. */
    public function isAffordable(int $payment, int $monthlyIncome): bool
    {
        return $monthlyIncome > 0 && $payment * Rate::SCALE <= $monthlyIncome * self::MAX_DEBT_RATIO;
    }

    /**
     * Splits each payment in interest and principal; the last one pays off what remains.
     *
     * @return list<AmortizationLine>
     */
    public function schedule(int $principal, int $months, int $annualRate): array
    {
        $lines = [];
        $payment = $this->monthlyPayment($principal, $months, $annualRate);
        $remaining = $principal;
        for ($month = 1; $month <= $months; $month++) {
            $interest = FixedPoint::divide($remaining * $annualRate, 12 * Rate::SCALE);
            $part = $month === $months ? $remaining : $payment - $interest;
            $remaining -= $part;
            $lines[] = new AmortizationLine($month, $part + $interest, $interest, $part, $remaining);
        }

        return $lines;
    }
}

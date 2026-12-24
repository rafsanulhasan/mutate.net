<?php

declare(strict_types=1);

namespace Bank\Application\TermDeposit;

use Bank\Domain\FixedPoint;
use Bank\Domain\Rate;

/** Works out the interest and fees of the Term Deposit product. */
final class TermDepositCalculator
{
    public const BASE_RATE = 25_000; // 2.50 %
    public const RATE_CAP = 40_000; // 4.00 %
    public const MONTHLY_FEE = 0;
    public const MINIMUM_BALANCE = 0;
    public const FREE_TRANSACTIONS = 0;
    public const PER_TRANSACTION_FEE = 5_00;
    public const FEE_CAP = 50_00;

    /** The yearly rate follows the balance and how long the contract has run. */
    public function annualRate(int $balance, int $tenureMonths): int
    {
        $rate = self::BASE_RATE;
        if ($balance >= 100_000_00) {
            $rate += 5_000; // 0.50 %
        } elseif ($balance >= 10_000_00) {
            $rate += 2_500; // 0.25 %
        }

        if ($tenureMonths > 24) {
            $rate += 2_500; // 0.25 %
        }

        return min($rate, self::RATE_CAP);
    }

    /** The interest of one month, rounded to cents. */
    public function monthlyInterest(int $balance, int $tenureMonths): int
    {
        if ($balance <= 0) {
            return 0;
        }

        return FixedPoint::divide($balance * $this->annualRate($balance, $tenureMonths), 12 * Rate::SCALE);
    }

    /** Charges low balances and extra transactions, up to the cap. */
    public function fee(int $balance, int $transactions): int
    {
        $fee = $balance < self::MINIMUM_BALANCE ? self::MONTHLY_FEE : 0;
        $extra = max(0, $transactions - self::FREE_TRANSACTIONS);
        $fee += $extra * self::PER_TRANSACTION_FEE;

        return min($fee, self::FEE_CAP);
    }

    /** The balance after some months of interest and fees, without transactions. */
    public function project(int $balance, int $months, int $tenureMonths = 0): int
    {
        $projected = $balance;
        for ($month = 0; $month < $months; $month++) {
            $projected += $this->monthlyInterest($projected, $tenureMonths + $month) - $this->fee($projected, 0);
        }

        return $projected;
    }

    /**
     * The interest of each month on an unchanged balance.
     *
     * @return list<int>
     */
    public function interestSchedule(int $balance, int $months, int $tenureMonths = 0): array
    {
        $schedule = [];
        for ($month = 0; $month < $months; $month++) {
            $schedule[] = $this->monthlyInterest($balance, $tenureMonths + $month);
        }

        return $schedule;
    }
}

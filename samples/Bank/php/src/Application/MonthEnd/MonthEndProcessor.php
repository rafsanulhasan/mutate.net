<?php

declare(strict_types=1);

namespace Bank\Application\MonthEnd;

use Bank\Application\Clock;
use Bank\Application\MonthEndParticipant;
use Bank\Domain\Date;

/** Runs month-end processing over every product, one after the other. */
final readonly class MonthEndProcessor
{
    /** @param list<MonthEndParticipant> $participants */
    public function __construct(private array $participants, private Clock $clock)
    {
    }

    /** Processes every product, in the order of the product codes. */
    public function run(Date $monthEnd): MonthEndReport
    {
        if ($monthEnd->addDays(1)->day() !== 1) {
            throw new \InvalidArgumentException('Month-end processing runs on the last day of a month.');
        }

        $started = $this->clock->now();
        $ordered = $this->participants;
        usort($ordered, fn (MonthEndParticipant $a, MonthEndParticipant $b): int => $a->product() <=> $b->product());
        $results = [];
        foreach ($ordered as $participant) {
            $results[] = $participant->applyMonthEnd($monthEnd);
        }

        return new MonthEndReport($monthEnd, $results, $started->diff($this->clock->now()));
    }

    public static function lastDayOf(int $year, int $month): Date
    {
        return Date::of($year, $month, 1)->addMonths(1)->addDays(-1);
    }
}

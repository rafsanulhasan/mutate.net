<?php

declare(strict_types=1);

namespace Bank\Application;

use Bank\Domain\Date;

/** A product that takes part in month-end processing. */
interface MonthEndParticipant
{
    public function product(): string;

    public function applyMonthEnd(Date $monthEnd): MonthEndResult;
}

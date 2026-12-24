<?php

declare(strict_types=1);

namespace Bank\Application\Statements;

use Bank\Application\AccountRepository;
use Bank\Application\Ledger;
use Bank\Domain\BankException;
use Bank\Domain\Date;

/** Builds monthly statements from the ledger. */
final readonly class StatementService
{
    public function __construct(private AccountRepository $accounts, private Ledger $ledger)
    {
    }

    /** Makes the statement of an account for a month, 1 to 12. */
    public function build(string $accountId, int $year, int $month): Statement
    {
        if ($month < 1 || $month > 12) {
            throw BankException::because('month.invalid', 'The month must be 1 to 12.');
        }

        if ($this->accounts->get($accountId) === null) {
            throw BankException::notFound('account');
        }

        $first = Date::of($year, $month, 1);
        $next = $first->addMonths(1);
        $opening = 0;
        $inMonth = [];
        foreach ($this->ledger->forAccount($accountId) as $entry) {
            $day = Date::ofMoment($entry->bookedAt);
            if ($day->days < $first->days) {
                $opening += $entry->signedAmount();
            }

            if ($day->days >= $first->days && $day->days < $next->days) {
                $inMonth[] = $entry;
            }
        }

        $closing = $opening;
        $credits = $debits = 0;
        $lines = $byKind = [];
        foreach ($inMonth as $entry) {
            $closing += $entry->signedAmount();
            $lines[] = new StatementLine(Date::ofMoment($entry->bookedAt), $entry->description, $entry->signedAmount(), $closing);
            if ($entry->isCredit()) {
                $credits += $entry->amount;
            } else {
                $debits += $entry->amount;
            }

            $byKind[$entry->kind->name] = ($byKind[$entry->kind->name] ?? 0) + $entry->amount;
        }

        return new Statement($accountId, $year, $month, $opening, $closing, $credits, $debits, $lines, $byKind);
    }
}

<?php

declare(strict_types=1);

namespace Bank\Application\Statements;

use Bank\Domain\Amount;

/** One month of an account. */
final readonly class Statement
{
    /**
     * @param list<StatementLine> $lines
     * @param array<string, int>  $byKind the total of each kind of booking, by its name
     */
    public function __construct(
        public string $accountId,
        public int $year,
        public int $month,
        public int $opening,
        public int $closing,
        public int $credits,
        public int $debits,
        public array $lines,
        public array $byKind,
    ) {
    }

    /** Writes the statement as text. */
    public function render(): string
    {
        $text = sprintf("Statement %d-%02d\n", $this->year, $this->month);
        $text .= sprintf("Opening balance %s\n", Amount::formatGrouped($this->opening));
        foreach ($this->lines as $line) {
            $text .= sprintf(
                "%s %-30s %12s %12s\n",
                $line->date,
                $line->description,
                Amount::formatGrouped($line->amount),
                Amount::formatGrouped($line->balance),
            );
        }

        return $text . sprintf("Closing balance %s\n", Amount::formatGrouped($this->closing));
    }
}

<?php

declare(strict_types=1);

namespace Bank\Domain;

/** A day without a time, counted from 1 January 1970, so that days compare and subtract as numbers. */
final readonly class Date implements \Stringable
{
    private const SECONDS_PER_DAY = 24 * 60 * 60;

    private const LAST_DAY = 2_932_896;

    private function __construct(public int $days)
    {
    }

    public static function of(int $year, int $month, int $day): self
    {
        return self::ofTimestamp((int) gmmktime(0, 0, 0, $month, $day, $year));
    }

    /** The day of a moment, in UTC. */
    public static function ofMoment(\DateTimeInterface $moment): self
    {
        return self::ofTimestamp($moment->getTimestamp());
    }

    /** The last day of year 9999. */
    public static function max(): self
    {
        return new self(self::LAST_DAY);
    }

    public function year(): int
    {
        return $this->part('Y');
    }

    public function month(): int
    {
        return $this->part('n');
    }

    /** The day of the month. */
    public function day(): int
    {
        return $this->part('j');
    }

    public function addDays(int $days): self
    {
        return new self($this->days + $days);
    }

    /** Moves by months; a day the month does not have becomes its last day. */
    public function addMonths(int $months): self
    {
        $first = self::of($this->year(), $this->month() + $months, 1);

        return $first->addDays(min($this->day(), $first->part('t')) - 1);
    }

    /** Moves by years; 29 February becomes the 28th in a year without it. */
    public function addYears(int $years): self
    {
        return $this->addMonths(12 * $years);
    }

    /** Writes 2026-06-15. */
    public function __toString(): string
    {
        return $this->format('Y-m-d');
    }

    private static function ofTimestamp(int $seconds): self
    {
        return new self((int) floor($seconds / self::SECONDS_PER_DAY));
    }

    private function part(string $format): int
    {
        return (int) $this->format($format);
    }

    private function format(string $format): string
    {
        return gmdate($format, $this->days * self::SECONDS_PER_DAY);
    }
}

<?php

declare(strict_types=1);

namespace Bank\Domain;

/** A customer of the bank. */
final readonly class Customer
{
    public function __construct(
        public string $id,
        public string $name,
        public Date $dateOfBirth,
        public string $country,
        public RiskRating $risk = RiskRating::Low,
        public Segment $segment = Segment::Retail,
        public int $monthlyIncome = 0,
    ) {
    }

    /** Counts full years. */
    public function ageOn(Date $today): int
    {
        $age = $today->year() - $this->dateOfBirth->year();
        if ($this->dateOfBirth->days > $today->addYears(-$age)->days) {
            $age--;
        }

        return $age;
    }

    public function isAdultOn(Date $today): bool
    {
        return $this->ageOn($today) >= 18;
    }

    /** The name, with a label for businesses. */
    public function displayName(): string
    {
        return $this->segment === Segment::Business ? "{$this->name} (business)" : $this->name;
    }

    public function withRisk(RiskRating $risk): self
    {
        return new self($this->id, $this->name, $this->dateOfBirth, $this->country, $risk, $this->segment, $this->monthlyIncome);
    }
}

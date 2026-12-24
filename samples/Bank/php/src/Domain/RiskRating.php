<?php

declare(strict_types=1);

namespace Bank\Domain;

/** How closely a customer is watched, from low to high. */
enum RiskRating: int
{
    case Low = 0;
    case Medium = 1;
    case High = 2;
    case Prohibited = 3;
}

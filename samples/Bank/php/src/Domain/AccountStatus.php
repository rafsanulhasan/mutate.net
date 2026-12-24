<?php

declare(strict_types=1);

namespace Bank\Domain;

/** Tells whether an account takes bookings. */
enum AccountStatus
{
    case Open;
    case Frozen;
    case Closed;
}

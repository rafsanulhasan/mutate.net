<?php

declare(strict_types=1);

namespace Bank\Domain;

/** The reason of a booking. */
enum EntryKind
{
    case Deposit;
    case Withdrawal;
    case TransferIn;
    case TransferOut;
    case Interest;
    case Fee;
    case Payment;
}

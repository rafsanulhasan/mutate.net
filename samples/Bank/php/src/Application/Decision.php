<?php

declare(strict_types=1);

namespace Bank\Application;

/** The outcome of scoring. */
enum Decision
{
    case Approve;
    case Review;
    case Block;
}

<?php

declare(strict_types=1);

namespace Bank\Domain;

/** The part of the market a customer belongs to. */
enum Segment
{
    case Retail;
    case Premier;
    case Business;
}

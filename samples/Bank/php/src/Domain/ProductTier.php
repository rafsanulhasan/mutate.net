<?php

declare(strict_types=1);

namespace Bank\Domain;

/** The terms a customer gets on a product. */
enum ProductTier
{
    case Bronze;
    case Silver;
    case Gold;
}

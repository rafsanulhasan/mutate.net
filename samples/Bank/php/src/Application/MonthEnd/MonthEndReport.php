<?php

declare(strict_types=1);

namespace Bank\Application\MonthEnd;

use Bank\Application\MonthEndResult;
use Bank\Domain\Date;

/** The outcome of month-end processing, by product. */
final readonly class MonthEndReport
{
    /** @param list<MonthEndResult> $products */
    public function __construct(
        public Date $monthEnd,
        public array $products,
        public \DateInterval $duration,
    ) {
    }

    public function totalCredited(): int
    {
        return array_sum(array_column($this->products, 'credited'));
    }

    public function totalCharged(): int
    {
        return array_sum(array_column($this->products, 'charged'));
    }

    /** The number of contracts processed. */
    public function contracts(): int
    {
        return array_sum(array_column($this->products, 'contracts'));
    }

    /** The product with the largest net amount, whatever its sign; null without products. */
    public function largest(): ?MonthEndResult
    {
        $largest = null;
        foreach ($this->products as $product) {
            if ($largest === null || abs($product->net()) > abs($largest->net())) {
                $largest = $product;
            }
        }

        return $largest;
    }
}

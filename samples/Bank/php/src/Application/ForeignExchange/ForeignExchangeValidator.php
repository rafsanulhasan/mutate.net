<?php

declare(strict_types=1);

namespace Bank\Application\ForeignExchange;

use Bank\Application\ProductRequest;
use Bank\Application\Validator;
use Bank\Domain\Currencies;
use Ramsey\Uuid\Uuid;

/**
 * Checks a request for the product.
 *
 * @extends Validator<ProductRequest>
 */
final class ForeignExchangeValidator extends Validator
{
    /** The largest amount of a contract. */
    public const MAX_AMOUNT = 1_000_000_00;

    /** The terms of a contract, in months. */
    public const MIN_TERM = 0;
    public const MAX_TERM = 0;

    public function __construct()
    {
        $this->ruleFor(fn (ProductRequest $r): bool => $r->customerId !== Uuid::NIL, 'customer.required', 'A customer is required.');
        $this->ruleFor(fn (ProductRequest $r): bool => $r->amount > 0, 'amount.positive', 'The amount must be positive.');
        $this->ruleFor(fn (ProductRequest $r): bool => $r->amount <= self::MAX_AMOUNT, 'amount.max', sprintf('The amount may not exceed %d.', intdiv(self::MAX_AMOUNT, 100)));
        $this->ruleFor(fn (ProductRequest $r): bool => $r->termMonths >= self::MIN_TERM && $r->termMonths <= self::MAX_TERM, 'term.range', sprintf('The term must be %d to %d months.', self::MIN_TERM, self::MAX_TERM));
        $this->ruleFor(fn (ProductRequest $r): bool => Currencies::isSupported($r->currency), 'currency.unsupported', 'The currency is not supported.');
        $this->ruleFor(fn (ProductRequest $r): bool => mb_strlen($r->purpose) <= 200, 'purpose.length', 'The purpose is too long.');
    }
}

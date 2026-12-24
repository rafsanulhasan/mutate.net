<?php

declare(strict_types=1);

namespace Bank\Application\Customers;

use Bank\Application\Validator;

/**
 * Checks a registration.
 *
 * @extends Validator<RegisterCustomer>
 */
final class CustomerValidator extends Validator
{
    public function __construct()
    {
        $this->ruleFor(fn (RegisterCustomer $r): bool => trim($r->name) !== '', 'name.required', 'A name is required.');
        $this->ruleFor(fn (RegisterCustomer $r): bool => mb_strlen($r->name) <= 100, 'name.length', 'The name is too long.');
        $this->ruleFor(fn (RegisterCustomer $r): bool => strlen($r->country) === 2 && ctype_upper($r->country), 'country.format', 'Use a two-letter country code.');
        $this->ruleFor(fn (RegisterCustomer $r): bool => $r->country !== 'XX' && $r->country !== 'ZZ', 'country.sanctioned', 'The bank does not serve this country.');
        $this->ruleFor(fn (RegisterCustomer $r): bool => $r->monthlyIncome >= 0, 'income.negative', 'The income cannot be negative.');
        $this->ruleFor(fn (RegisterCustomer $r): bool => $r->dateOfBirth->year() >= 1900, 'dob.range', 'The date of birth is not plausible.');
    }
}

<?php

declare(strict_types=1);

namespace Bank\Application;

use Bank\Domain\BankError;
use Bank\Domain\BankException;

/**
 * A list of rules over a request; each broken rule is an error with a code.
 *
 * @template T of object
 */
abstract class Validator
{
    /** @var list<array{\Closure(T): bool, BankError}> */
    private array $rules = [];

    /**
     * The errors of the rules the request breaks.
     *
     * @param T $request
     *
     * @return list<BankError>
     */
    final public function validate(object $request): array
    {
        $errors = [];
        foreach ($this->rules as [$holds, $error]) {
            if (!$holds($request)) {
                $errors[] = $error;
            }
        }

        return $errors;
    }

    /** @param T $request */
    final public function isValid(object $request): bool
    {
        return $this->validate($request) === [];
    }

    /**
     * Refuses a request that breaks a rule, with every reason.
     *
     * @param T $request
     */
    final public function ensureValid(object $request): void
    {
        $errors = $this->validate($request);
        if ($errors !== []) {
            throw new BankException(...$errors);
        }
    }

    /** @param \Closure(T): bool $holds */
    protected function ruleFor(\Closure $holds, string $code, string $message): void
    {
        $this->rules[] = [$holds, new BankError($code, $message)];
    }
}

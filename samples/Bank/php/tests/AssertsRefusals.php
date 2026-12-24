<?php

declare(strict_types=1);

namespace Bank\Tests;

use Bank\Domain\BankException;

/** Checks that the bank refuses a request, also when a test makes several. */
trait AssertsRefusals
{
    private static function assertRefused(string $code, \Closure $action): BankException
    {
        $refusal = self::refusalOf($action);
        self::assertTrue($refusal->hasCode($code), "{$refusal->getMessage()} is not {$code}");

        return $refusal;
    }

    private static function refusalOf(\Closure $action): BankException
    {
        try {
            $action();
        } catch (BankException $refusal) {
            return $refusal;
        }

        self::fail('The request was not refused.');
    }
}

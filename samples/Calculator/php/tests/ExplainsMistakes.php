<?php

declare(strict_types=1);

namespace Calculator\Tests;

use Calculator\CalculatorException;

/** Checks for a calculator error, also when a test makes several. */
trait ExplainsMistakes
{
    /** @param string|null $message the message to expect, or none to accept any */
    private static function assertMistake(\Closure $action, ?string $message = null): void
    {
        try {
            $action();
        } catch (CalculatorException $e) {
            self::assertSame($message ?? $e->getMessage(), $e->getMessage());

            return;
        }

        self::fail('No mistake was explained.');
    }
}

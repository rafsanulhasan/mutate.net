<?php

declare(strict_types=1);

namespace Bank\Infrastructure;

/** A message sent to a customer. */
final readonly class Notification
{
    /** @param array<string, string> $values */
    public function __construct(public string $customerId, public string $template, public array $values)
    {
    }
}

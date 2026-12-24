<?php

declare(strict_types=1);

namespace Bank\Application;

/** Sends messages to customers. */
interface NotificationSender
{
    /** @param array<string, string> $values */
    public function send(string $customerId, string $template, array $values): void;
}

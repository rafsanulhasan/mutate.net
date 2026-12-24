<?php

declare(strict_types=1);

namespace Bank\Infrastructure;

use Bank\Application\NotificationSender;

/** Keeps sent notifications, so that tests and the back office can read them. */
final class InMemoryNotificationSender implements NotificationSender
{
    /** @var list<Notification> */
    private array $sent = [];

    public function send(string $customerId, string $template, array $values): void
    {
        $this->sent[] = new Notification($customerId, $template, $values);
    }

    /**
     * The notifications, the oldest first.
     *
     * @return list<Notification>
     */
    public function sent(): array
    {
        return $this->sent;
    }
}

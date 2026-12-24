package bank.infrastructure;

import bank.application.NotificationSender;
import java.util.List;
import java.util.Map;
import java.util.UUID;
import java.util.concurrent.CopyOnWriteArrayList;

/** Keeps sent notifications, so tests and the back office can read them. */
public final class InMemoryNotificationSender implements NotificationSender {
    private final List<Notification> sent = new CopyOnWriteArrayList<>();

    @Override
    public void send(UUID customerId, String template, Map<String, String> values) {
        sent.add(new Notification(customerId, template, values));
    }

    /** The notifications, the oldest first. */
    public List<Notification> sent() {
        return List.copyOf(sent);
    }
}

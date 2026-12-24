package bank.application;

import java.util.Map;
import java.util.UUID;

/** Sends messages to customers. */
public interface NotificationSender {
    void send(UUID customerId, String template, Map<String, String> values);
}

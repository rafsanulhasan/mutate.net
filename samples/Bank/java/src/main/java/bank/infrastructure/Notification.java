package bank.infrastructure;

import java.util.Map;
import java.util.UUID;

/** A message sent to a customer. */
public record Notification(UUID customerId, String template, Map<String, String> values) {
}

package bank.infrastructure;

import java.time.Duration;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.UUID;
import java.util.function.Predicate;

/** A thread-safe in-memory table with an optional simulated latency. It lists its items in the order they were first put. */
abstract class InMemoryStore<T> {
    private final Map<UUID, T> items = new LinkedHashMap<>();
    private final Duration latency;

    InMemoryStore(InfrastructureOptions options) {
        latency = options.latency();
    }

    final Optional<T> find(UUID id) {
        delay();
        synchronized (items) {
            return Optional.ofNullable(items.get(id));
        }
    }

    final void put(UUID id, T item) {
        delay();
        synchronized (items) {
            items.put(id, item);
        }
    }

    final List<T> where(Predicate<T> matches) {
        delay();
        synchronized (items) {
            return items.values().stream().filter(matches).toList();
        }
    }

    private void delay() {
        if (latency.compareTo(Duration.ZERO) > 0) {
            try {
                Thread.sleep(latency.toMillis());
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
                throw new IllegalStateException("Interrupted while waiting for a store.", e);
            }
        }
    }
}

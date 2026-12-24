package bank.infrastructure;

import bank.application.Clock;
import java.time.Instant;

/** The system clock, or a fixed one. */
public final class SystemClock implements Clock {
    private final Instant fixedNow;

    public SystemClock(InfrastructureOptions options) {
        fixedNow = options.fixedNow();
    }

    @Override
    public Instant now() {
        return fixedNow == null ? Instant.now() : fixedNow;
    }
}

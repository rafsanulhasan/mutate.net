package bank.application;

import java.time.Instant;
import java.time.LocalDate;
import java.time.ZoneOffset;

/** Tells the time. */
public interface Clock {
    Instant now();

    /** The day on the clock, in UTC. */
    default LocalDate today() {
        return LocalDate.ofInstant(now(), ZoneOffset.UTC);
    }
}

package bank.infrastructure;

import java.time.Duration;
import java.time.Instant;

/**
 * How the in-memory infrastructure behaves.
 *
 * @param latency a delay on every repository call, standing in for a database round trip
 * @param fixedNow the fixed "now" of the clock; null uses the system clock
 */
public record InfrastructureOptions(Duration latency, Instant fixedNow) {
}

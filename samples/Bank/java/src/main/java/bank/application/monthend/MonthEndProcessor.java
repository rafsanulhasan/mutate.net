package bank.application.monthend;

import bank.application.Clock;
import bank.application.MonthEndParticipant;
import bank.application.MonthEndResult;
import java.time.Duration;
import java.time.Instant;
import java.time.LocalDate;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.List;

/** Runs month-end processing over every product, one after the other. */
public final class MonthEndProcessor {
    private final List<MonthEndParticipant> participants;
    private final Clock clock;

    public MonthEndProcessor(List<MonthEndParticipant> participants, Clock clock) {
        this.participants = participants;
        this.clock = clock;
    }

    /** Processes every product, in the order of the product codes. */
    public MonthEndReport run(LocalDate monthEnd) {
        if (monthEnd.plusDays(1).getDayOfMonth() != 1) {
            throw new IllegalArgumentException("Month-end processing runs on the last day of a month.");
        }

        Instant started = clock.now();
        List<MonthEndParticipant> ordered = new ArrayList<>(participants);
        ordered.sort(Comparator.comparing(MonthEndParticipant::product));
        List<MonthEndResult> results = new ArrayList<>();
        for (MonthEndParticipant participant : ordered) {
            results.add(participant.applyMonthEnd(monthEnd));
        }

        return new MonthEndReport(monthEnd, results, Duration.between(started, clock.now()));
    }

    /** The last day of a month, 1 to 12. */
    public static LocalDate lastDayOf(int year, int month) {
        return LocalDate.of(year, month, 1).plusMonths(1).minusDays(1);
    }
}

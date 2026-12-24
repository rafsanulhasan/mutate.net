package bank.application;

import java.time.LocalDate;

/** A product that takes part in month-end processing. */
public interface MonthEndParticipant {
    String product();

    MonthEndResult applyMonthEnd(LocalDate monthEnd);
}

package bank.application;

import java.math.BigDecimal;

/** What month-end processing booked for one product. */
public record MonthEndResult(String product, int contracts, BigDecimal credited, BigDecimal charged) {
    /** What the customers gained. */
    public BigDecimal net() {
        return credited.subtract(charged);
    }
}

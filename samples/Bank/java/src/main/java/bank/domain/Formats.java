package bank.domain;

import java.math.BigDecimal;
import java.math.RoundingMode;
import java.util.Locale;

/** Amounts and rates as text, rounded half away from zero. */
public final class Formats {
    private Formats() {
    }

    /** Writes 1234.50. */
    public static String plain(BigDecimal amount) {
        return amount.setScale(2, RoundingMode.HALF_UP).toPlainString();
    }

    /** Writes 1,234.50. */
    public static String grouped(BigDecimal amount) {
        return grouped(amount, 2);
    }

    /** Writes an amount with thousands separators and a number of decimals. */
    public static String grouped(BigDecimal amount, int places) {
        return String.format(Locale.ROOT, "%,." + places + "f", amount);
    }

    /** Writes 0.039 as "3.90 %". */
    public static String percent(BigDecimal rate) {
        return plain(rate.movePointRight(2)) + " %";
    }
}

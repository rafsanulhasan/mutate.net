package bank.application.savings;

import java.math.BigDecimal;
import java.math.RoundingMode;
import java.util.List;
import java.util.stream.IntStream;

/** Works out the interest and fees of the Savings product. */
public final class SavingsCalculator {
    public static final BigDecimal BASE_RATE = new BigDecimal("0.0150");
    public static final BigDecimal RATE_CAP = new BigDecimal("0.0300");
    public static final BigDecimal MONTHLY_FEE = new BigDecimal("4.00");
    public static final BigDecimal MINIMUM_BALANCE = new BigDecimal("1000.00");
    public static final int FREE_TRANSACTIONS = 5;
    public static final BigDecimal PER_TRANSACTION_FEE = new BigDecimal("0.25");
    public static final BigDecimal FEE_CAP = new BigDecimal("15.00");

    private static final BigDecimal MONTHS_PER_YEAR = BigDecimal.valueOf(12);

    /** Follows the balance and how long the contract has run. */
    public BigDecimal annualRate(BigDecimal balance, int tenureMonths) {
        BigDecimal rate = BASE_RATE;
        if (balance.compareTo(new BigDecimal("50000")) >= 0) {
            rate = rate.add(new BigDecimal("0.0090"));
        } else if (balance.compareTo(new BigDecimal("5000")) >= 0) {
            rate = rate.add(new BigDecimal("0.0040"));
        }

        if (tenureMonths > 24) {
            rate = rate.add(new BigDecimal("0.0025"));
        }

        return rate.min(RATE_CAP);
    }

    /** The interest of one month, rounded to cents. */
    public BigDecimal monthlyInterest(BigDecimal balance, int tenureMonths) {
        if (balance.signum() <= 0) {
            return BigDecimal.ZERO;
        }

        return balance.multiply(annualRate(balance, tenureMonths)).divide(MONTHS_PER_YEAR, 2, RoundingMode.HALF_EVEN);
    }

    /** Charges low balances and extra transactions, up to the cap. */
    public BigDecimal fee(BigDecimal balance, int transactions) {
        BigDecimal fee = balance.compareTo(MINIMUM_BALANCE) < 0 ? MONTHLY_FEE : BigDecimal.ZERO;
        int extra = Math.max(0, transactions - FREE_TRANSACTIONS);
        return fee.add(PER_TRANSACTION_FEE.multiply(BigDecimal.valueOf(extra))).min(FEE_CAP);
    }

    /** The balance after some months of interest and fees, without transactions. */
    public BigDecimal project(BigDecimal balance, int months, int tenureMonths) {
        BigDecimal projected = balance;
        for (int month = 0; month < months; month++) {
            BigDecimal interest = monthlyInterest(projected, tenureMonths + month);
            projected = projected.add(interest).subtract(fee(projected, 0));
        }

        return projected;
    }

    /** The interest of each month on an unchanged balance. */
    public List<BigDecimal> interestSchedule(BigDecimal balance, int months, int tenureMonths) {
        return IntStream.range(0, months).mapToObj(month -> monthlyInterest(balance, tenureMonths + month)).toList();
    }
}

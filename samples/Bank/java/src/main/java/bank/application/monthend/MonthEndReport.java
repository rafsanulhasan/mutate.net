package bank.application.monthend;

import bank.application.MonthEndResult;
import java.math.BigDecimal;
import java.time.Duration;
import java.time.LocalDate;
import java.util.Comparator;
import java.util.List;
import java.util.Optional;

/** The outcome of month-end processing, by product. */
public record MonthEndReport(LocalDate monthEnd, List<MonthEndResult> products, Duration duration) {
    public BigDecimal totalCredited() {
        return products.stream().map(MonthEndResult::credited).reduce(BigDecimal.ZERO, BigDecimal::add);
    }

    public BigDecimal totalCharged() {
        return products.stream().map(MonthEndResult::charged).reduce(BigDecimal.ZERO, BigDecimal::add);
    }

    /** The number of contracts processed. */
    public int contracts() {
        return products.stream().mapToInt(MonthEndResult::contracts).sum();
    }

    /** The product with the largest net amount, whatever its sign; empty without products. */
    public Optional<MonthEndResult> largest() {
        Comparator<MonthEndResult> bySize = Comparator.comparing(p -> p.net().abs());
        return products.stream().sorted(bySize.reversed()).findFirst();
    }
}

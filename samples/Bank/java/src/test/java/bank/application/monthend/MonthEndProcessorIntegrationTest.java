package bank.application.monthend;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;

import bank.BankFixture;
import bank.application.MonthEndResult;
import java.time.LocalDate;
import java.util.List;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

@Tag("integration")
class MonthEndProcessorIntegrationTest {
    @Test
    void monthEndProcessesEveryProduct() {
        BankFixture fixture = BankFixture.endToEnd();
        fixture.customerWithEveryProduct();
        MonthEndReport report = fixture.bank().monthEnd().run(MonthEndProcessor.lastDayOf(2026, 6));
        assertEquals(12, report.products().size());
        assertTrue(report.contracts() >= 12);
        assertTrue(report.totalCredited().signum() > 0);
        assertTrue(report.totalCharged().signum() > 0);
        assertTrue(report.largest().isPresent());

        List<String> codes = report.products().stream().map(MonthEndResult::product).toList();
        assertEquals(codes.stream().sorted().toList(), codes);
    }

    @Test
    void monthEndIsRefusedMidMonth() {
        MonthEndProcessor processor = BankFixture.endToEnd().bank().monthEnd();
        assertThrows(IllegalArgumentException.class, () -> processor.run(LocalDate.of(2026, 6, 15)));
    }

    @ParameterizedTest
    @CsvSource({"2026, 2, 28", "2028, 2, 29", "2026, 12, 31"})
    void lastDayOfAMonth(int year, int month, int day) {
        assertEquals(LocalDate.of(year, month, day), MonthEndProcessor.lastDayOf(year, month));
    }
}

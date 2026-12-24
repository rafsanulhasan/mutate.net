package bank.application.personalloan;

import static org.junit.jupiter.api.Assertions.assertEquals;

import bank.application.ProductContract;
import bank.domain.ProductTier;
import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.List;
import java.util.UUID;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class PersonalLoanMapperTest {
    private static final LocalDate TODAY = LocalDate.of(2026, 6, 15);

    private static ProductContract contract(int term, LocalDate start, String amount) {
        return new ProductContract(
            UUID.fromString("01234567-89ab-cdef-0123-456789abcdef"),
            UUID.randomUUID(),
            UUID.randomUUID(),
            PersonalLoanService.PRODUCT_CODE,
            new BigDecimal(amount),
            term,
            new BigDecimal("0.0425"),
            ProductTier.SILVER,
            start);
    }

    @ParameterizedTest
    @CsvSource({
        "0, open-ended",
        "30, 2 years 6 months",
    })
    void termIsWrittenOut(int term, String expected) {
        assertEquals(expected, PersonalLoanMapper.toView(contract(term, TODAY, "1234.50"), TODAY).term());
    }

    @Test
    void viewShowsReferenceAmountAndStatus() {
        PersonalLoanView view = PersonalLoanMapper.toView(contract(12, TODAY.minusMonths(13), "1234.50"), TODAY);
        assertEquals("PER12-01234567", view.reference());
        assertEquals("1,234.50", view.amount());
        assertEquals("silver", view.tier());
        assertEquals("ended", view.status());
        assertEquals("pending", PersonalLoanMapper.toView(contract(12, TODAY.plusDays(1), "1234.50"), TODAY).status());

        List<PersonalLoanView> views =
            PersonalLoanMapper.toViews(List.of(contract(0, TODAY, "1234.50"), contract(0, TODAY, "2000.00")), TODAY);
        assertEquals(List.of("2,000.00", "1,234.50"), views.stream().map(PersonalLoanView::amount).toList());
    }
}

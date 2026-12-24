package bank.application.reporting;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertTrue;

import bank.BankFixture;
import bank.domain.Customer;
import bank.domain.RiskRating;
import java.util.List;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;

@Tag("integration")
class ReportingServiceIntegrationTest {
    @Test
    void reportingShowsExposurePerProductAndRisk() {
        BankFixture fixture = BankFixture.endToEnd();
        Customer customer = fixture.customerWithEveryProduct();
        ReportingService reporting = fixture.bank().reporting();

        List<ExposureLine> exposure = reporting.exposure();
        assertEquals(12, exposure.size());
        assertTrue(exposure.stream().allMatch(line -> line.amount().signum() > 0 && line.contracts() > 0));
        assertTrue(reporting.exposureByRisk().get(RiskRating.LOW).signum() > 0);

        List<CustomerExposure> top = reporting.topCustomers(3);
        assertEquals(3, top.size());
        assertTrue(top.get(0).amount().compareTo(top.get(1).amount()) >= 0);
        assertTrue(reporting.topCustomers(1000).stream().anyMatch(c -> c.customerId().equals(customer.id())));
    }
}

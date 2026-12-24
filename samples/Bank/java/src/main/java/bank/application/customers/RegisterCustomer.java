package bank.application.customers;

import bank.domain.Segment;
import java.math.BigDecimal;
import java.time.LocalDate;

/** A request to become a customer. */
public record RegisterCustomer(String name, LocalDate dateOfBirth, String country, Segment segment, BigDecimal monthlyIncome) {
}

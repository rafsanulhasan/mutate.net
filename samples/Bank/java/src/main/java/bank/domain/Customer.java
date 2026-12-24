package bank.domain;

import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.UUID;

/** A customer of the bank. */
public record Customer(
    UUID id, String name, LocalDate dateOfBirth, String country, RiskRating risk, Segment segment, BigDecimal monthlyIncome) {

    /** The age in full years. */
    public int ageOn(LocalDate today) {
        int age = today.getYear() - dateOfBirth.getYear();
        if (dateOfBirth.isAfter(today.minusYears(age))) {
            age--;
        }

        return age;
    }

    public boolean isAdultOn(LocalDate today) {
        return ageOn(today) >= 18;
    }

    /** The name, with a label for businesses. */
    public String displayName() {
        return segment == Segment.BUSINESS ? name + " (business)" : name;
    }

    public Customer withRisk(RiskRating rating) {
        return new Customer(id, name, dateOfBirth, country, rating, segment, monthlyIncome);
    }
}

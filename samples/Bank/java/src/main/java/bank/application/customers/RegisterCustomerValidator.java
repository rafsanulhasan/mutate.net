package bank.application.customers;

import bank.application.Validator;
import java.util.Set;

/** Checks a registration. */
public final class RegisterCustomerValidator extends Validator<RegisterCustomer> {
    private static final Set<String> SANCTIONED_COUNTRIES = Set.of("XX", "ZZ");

    public RegisterCustomerValidator() {
        ruleFor(r -> !r.name().isBlank(), "name.required", "A name is required.");
        ruleFor(r -> r.name().length() <= 100, "name.length", "The name is too long.");
        ruleFor(r -> r.country().length() == 2 && isUpper(r.country()), "country.format", "Use a two-letter country code.");
        ruleFor(r -> !SANCTIONED_COUNTRIES.contains(r.country()), "country.sanctioned", "The bank does not serve this country.");
        ruleFor(r -> r.monthlyIncome().signum() >= 0, "income.negative", "The income cannot be negative.");
        ruleFor(r -> r.dateOfBirth().getYear() >= 1900, "dob.range", "The date of birth is not plausible.");
    }

    private static boolean isUpper(String text) {
        return text.chars().allMatch(Character::isUpperCase);
    }
}

package bank.application;

import bank.domain.BankError;
import java.util.ArrayList;
import java.util.List;
import java.util.function.Predicate;

/** A list of rules over a request; each broken rule is an error with a code. */
public abstract class Validator<T> {
    private final List<Rule<T>> rules = new ArrayList<>();

    protected final void ruleFor(Predicate<T> holds, String code, String message) {
        rules.add(new Rule<>(holds, new BankError(code, message)));
    }

    /** An error for each rule the request breaks. */
    public final List<BankError> validate(T request) {
        List<BankError> errors = new ArrayList<>();
        for (Rule<T> rule : rules) {
            if (!rule.holds().test(request)) {
                errors.add(rule.error());
            }
        }

        return errors;
    }

    public final boolean isValid(T request) {
        return validate(request).isEmpty();
    }

    private record Rule<T>(Predicate<T> holds, BankError error) {
    }
}

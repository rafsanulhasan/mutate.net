package bank.domain;

import java.util.List;

/** The outcome of an operation that can fail on business rules: a value, or every error. */
public record Result<T>(T value, List<BankError> errors) {
    public static <T> Result<T> ok(T value) {
        return new Result<>(value, List.of());
    }

    public static <T> Result<T> fail(String code, String message) {
        return fail(new BankError(code, message));
    }

    public static <T> Result<T> fail(BankError error) {
        return fail(List.of(error));
    }

    public static <T> Result<T> fail(List<BankError> errors) {
        return new Result<>(null, errors);
    }

    public boolean isSuccess() {
        return errors.isEmpty();
    }

    public boolean hasError(String code) {
        return errors.stream().anyMatch(e -> e.code().equals(code));
    }
}

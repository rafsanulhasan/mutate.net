package bank.domain;

/** A validation or business error, by code. */
public record BankError(String code, String message) {
    public static BankError notFound(String what) {
        return new BankError(what + ".notFound", what + " was not found.");
    }
}

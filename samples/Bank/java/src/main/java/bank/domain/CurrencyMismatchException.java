package bank.domain;

/** Thrown when amounts in different currencies are combined. */
public final class CurrencyMismatchException extends DomainException {
    private static final long serialVersionUID = 1L;

    public CurrencyMismatchException(String left, String right) {
        super("Cannot combine " + left + " and " + right + ".");
    }
}

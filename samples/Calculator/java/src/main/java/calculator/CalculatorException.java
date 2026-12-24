package calculator;

/** An expression or operation the calculator cannot work out; the message is meant for its user. */
public final class CalculatorException extends RuntimeException {
    private static final long serialVersionUID = 1L;

    public CalculatorException(String message) {
        super(message);
    }
}

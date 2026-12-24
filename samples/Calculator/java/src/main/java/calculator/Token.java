package calculator;

/** One piece of an expression, and where it starts. */
public record Token(TokenKind kind, String text, double value, int position) {
}

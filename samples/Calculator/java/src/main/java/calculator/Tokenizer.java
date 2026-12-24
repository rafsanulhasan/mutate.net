package calculator;

import java.util.ArrayList;
import java.util.List;

/** Splits an expression into numbers, names and symbols. */
public final class Tokenizer {
    private static final String SYMBOLS = "+-*/%^!(),=";

    private Tokenizer() {
    }

    /** The tokens of an expression, with an end token after them. */
    public static List<Token> tokenize(String text) {
        List<Token> tokens = new ArrayList<>();
        int position = 0;
        while (position < text.length()) {
            char c = text.charAt(position);
            if (c == ' ' || c == '\t') {
                position++;
            } else if (isDigit(c) || c == '.') {
                int end = numberEnd(text, position);
                String number = text.substring(position, end);
                tokens.add(new Token(TokenKind.NUMBER, number, parseNumber(number), position));
                position = end;
            } else if (isLetter(c)) {
                int end = position + 1;
                while (end < text.length() && (isLetter(text.charAt(end)) || isDigit(text.charAt(end)))) {
                    end++;
                }

                tokens.add(new Token(TokenKind.NAME, text.substring(position, end), 0, position));
                position = end;
            } else if (SYMBOLS.indexOf(c) >= 0) {
                tokens.add(new Token(TokenKind.SYMBOL, String.valueOf(c), 0, position));
                position++;
            } else {
                String unknown = Character.toString(text.codePointAt(position));
                throw new CalculatorException("unexpected '" + unknown + "' at " + position);
            }
        }

        tokens.add(new Token(TokenKind.END, "", 0, text.length()));
        return tokens;
    }

    private static double parseNumber(String number) {
        try {
            return Double.parseDouble(number);
        } catch (NumberFormatException e) {
            throw new CalculatorException("'" + number + "' is not a number");
        }
    }

    /** The end of digits, an optional fraction and an optional exponent ("12.5e-3"). */
    private static int numberEnd(String text, int start) {
        int end = start;
        while (end < text.length() && (isDigit(text.charAt(end)) || text.charAt(end) == '.')) {
            end++;
        }

        if (end < text.length() && text.charAt(end) == 'e') {
            int exponent = end + 1;
            if (exponent < text.length() && (text.charAt(exponent) == '+' || text.charAt(exponent) == '-')) {
                exponent++;
            }

            if (exponent < text.length() && isDigit(text.charAt(exponent))) {
                end = exponent;
                while (end < text.length() && isDigit(text.charAt(end))) {
                    end++;
                }
            }
        }

        return end;
    }

    private static boolean isDigit(char c) {
        return c >= '0' && c <= '9';
    }

    private static boolean isLetter(char c) {
        return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';
    }
}

package calculator;

import static calculator.Errors.assertFails;
import static org.junit.jupiter.api.Assertions.assertEquals;

import java.util.List;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class TokenizerTest {
    private static List<String> texts(String expression) {
        return Tokenizer.tokenize(expression).stream().map(Token::text).toList();
    }

    @ParameterizedTest
    @CsvSource({"7, 7", "12.5, 12.5", ".5, 0.5", "2e3, 2000", "25e-1, 2.5", "1e+2, 100", "90, 90"})
    void readsANumber(String text, double value) {
        assertEquals(
            List.of(new Token(TokenKind.NUMBER, text, value, 0), new Token(TokenKind.END, "", 0, text.length())),
            Tokenizer.tokenize(text));
    }

    @Test
    void splitsNamesNumbersAndSymbols() {
        List<Token> tokens = Tokenizer.tokenize("x_1 +\t2*Zz(a9)");

        assertEquals(List.of("x_1", "+", "2", "*", "Zz", "(", "a9", ")", ""), tokens.stream().map(Token::text).toList());
        assertEquals(List.of(0, 4, 6, 7, 8, 10, 11, 13, 14), tokens.stream().map(Token::position).toList());
        assertEquals(TokenKind.NAME, tokens.get(0).kind());
        assertEquals(TokenKind.SYMBOL, tokens.get(1).kind());
    }

    @Test
    void anEWithoutDigitsIsAName() {
        assertEquals(List.of("2", "e", ""), texts("2e"));
        assertEquals(List.of("2", "e", "+", ""), texts("2e+"));
    }

    @ParameterizedTest
    @CsvSource(quoteCharacter = '"', value = {
        "1.2.3, '1.2.3' is not a number",
        "., '.' is not a number",
        "1 # 2, unexpected '#' at 2",
    })
    void rejectsWhatItDoesNotKnow(String text, String message) {
        assertFails(message, () -> Tokenizer.tokenize(text));
    }
}

package calculator;

import static calculator.Errors.assertFails;
import static org.junit.jupiter.api.Assertions.assertEquals;

import java.util.Map;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

class ExpressionTest {
    /** Sends an expression through the tokenizer and the parser, without a session around them. */
    private static double workOut(String expression) {
        return new Parser(Tokenizer.tokenize(expression), Map.of("pi", Math.PI, "e", Math.E)).evaluate();
    }

    @ParameterizedTest
    @CsvSource(delimiter = '|', value = {
        "1 + 2       | 3",
        "7 - 2 - 1   | 4",
        "2 + 3 * 4   | 14",
        "(2 + 3) * 4 | 20",
        "12 / 4 / 3  | 1",
        "7 % 4       | 3",
        "-7 % 4      | 1",
        "-3 + 5      | 2",
        "+3          | 3",
        "--3         | 3",
        "2 ^ 3 ^ 2   | 512",
        "-2 ^ 2      | -4",
        "2 ^ -1      | 0.5",
        "3! + 1      | 7",
        "3!!         | 720",
        "2 * pi      | 6.283185307179586",
    })
    void evaluates(String expression, double expected) {
        assertEquals(expected, workOut(expression), 1e-12);
    }

    @ParameterizedTest
    @CsvSource(delimiter = '|', value = {
        "sqrt(16)                      | 4",
        "abs(-3)                       | 3",
        "sin(0)                        | 0",
        "cos(0)                        | 1",
        "tan(0)                        | 0",
        "sin(1)                        | 0.8414709848078965",
        "tan(1)                        | 1.5574077246549023",
        "ln(e)                         | 1",
        "log(1000)                     | 3",
        "log(8, 2)                     | 3",
        "round(2.5)                    | 3",
        "round(2.345, 1)               | 2.3",
        "gcd(12, 18)                   | 6",
        "lcm(4, 6)                     | 12",
        "sum()                         | 0",
        "sum(1, 2, 3)                  | 6",
        "mean(1, 2, 6)                 | 3",
        "median(5, 1, 3)               | 3",
        "stdev(2, 4, 4, 4, 5, 5, 7, 9) | 2",
        "min(3, 1, 2)                  | 1",
        "max(1, 3, 2)                  | 3",
    })
    void callsFunctions(String expression, double expected) {
        assertEquals(expected, workOut(expression), 1e-12);
    }

    @ParameterizedTest
    @CsvSource(delimiter = '|', quoteCharacter = '"', value = {
        "\"\"         | the expression is not complete",
        "1 +          | the expression is not complete",
        "1 2          | unexpected '2' at 2",
        "* 2          | unexpected '*' at 0",
        "(1 + 2       | expected ')' at 6",
        "sum(1, 2     | expected ')' at 8",
        "nope         | unknown name 'nope'",
        "nope(1)      | unknown function 'nope'",
        "sqrt(1, 2)   | wrong number of arguments for 'sqrt'",
        "sqrt()       | wrong number of arguments for 'sqrt'",
        "log(1, 2, 3) | wrong number of arguments for 'log'",
        "gcd(1)       | wrong number of arguments for 'gcd'",
        "1 / 0        | cannot divide by zero",
        "1 % 0        | cannot divide by zero",
    })
    void explainsWhatIsWrong(String expression, String message) {
        assertFails(message, () -> workOut(expression));
    }
}

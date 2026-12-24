package calculator;

import java.util.ArrayList;
import java.util.List;
import java.util.Map;

/**
 * Works out an expression by recursive descent. From loose to tight: + and -, then * / %, then a sign,
 * then ^ (right to left), then !.
 */
public final class Parser {
    private final List<Token> tokens;
    private final Map<String, Double> variables;
    private int next;

    /** Makes a parser over tokens that end with an end token. */
    public Parser(List<Token> tokens, Map<String, Double> variables) {
        this.tokens = tokens;
        this.variables = variables;
    }

    /** Works out the whole expression. */
    public double evaluate() {
        double value = sum();
        Token token = current();
        if (token.kind() != TokenKind.END) {
            throw new CalculatorException("unexpected '" + token.text() + "' at " + token.position());
        }

        return value;
    }

    private Token current() {
        return tokens.get(next);
    }

    private double sum() {
        double value = product();
        while (true) {
            if (accept("+")) {
                value += product();
            } else if (accept("-")) {
                value -= product();
            } else {
                return value;
            }
        }
    }

    private double product() {
        double value = signed();
        while (true) {
            if (accept("*")) {
                value *= signed();
            } else if (accept("/")) {
                value = Arithmetic.divide(value, signed());
            } else if (accept("%")) {
                value = Arithmetic.modulo(value, signed());
            } else {
                return value;
            }
        }
    }

    private double signed() {
        if (accept("-")) {
            return -signed();
        }

        if (accept("+")) {
            return signed();
        }

        return power();
    }

    private double power() {
        double value = postfix();
        return accept("^") ? Arithmetic.power(value, signed()) : value;
    }

    private double postfix() {
        double value = primary();
        while (accept("!")) {
            value = Arithmetic.factorial(value);
        }

        return value;
    }

    private double primary() {
        Token token = current();
        if (token.kind() == TokenKind.NUMBER) {
            next++;
            return token.value();
        }

        if (token.kind() == TokenKind.NAME) {
            next++;
            return accept("(") ? Functions.call(token.text(), arguments()) : variable(token.text());
        }

        if (accept("(")) {
            double value = sum();
            expect(")");
            return value;
        }

        throw new CalculatorException(token.kind() == TokenKind.END
            ? "the expression is not complete"
            : "unexpected '" + token.text() + "' at " + token.position());
    }

    private List<Double> arguments() {
        List<Double> arguments = new ArrayList<>();
        if (accept(")")) {
            return arguments;
        }

        do {
            arguments.add(sum());
        } while (accept(","));

        expect(")");
        return arguments;
    }

    private double variable(String name) {
        Double value = variables.get(name);
        if (value == null) {
            throw new CalculatorException("unknown name '" + name + "'");
        }

        return value;
    }

    private boolean accept(String symbol) {
        Token token = current();
        if (token.kind() == TokenKind.SYMBOL && token.text().equals(symbol)) {
            next++;
            return true;
        }

        return false;
    }

    private void expect(String symbol) {
        if (!accept(symbol)) {
            throw new CalculatorException("expected '" + symbol + "' at " + current().position());
        }
    }
}

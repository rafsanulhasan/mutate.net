package calculator;

import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

/** A calculator as its user sees it: expressions, variables, the last answer, a memory key and a history. */
public final class CalculatorSession {
    /** The number of lines a session remembers. */
    public static final int HISTORY_LIMIT = 20;

    private final Map<String, Double> variables = new HashMap<>(Map.of("pi", Math.PI, "e", Math.E, "ans", 0.0));
    private final List<HistoryEntry> history = new ArrayList<>();
    private double memory;

    public double memory() {
        return memory;
    }

    /** The last answer. */
    public double answer() {
        return variables.get("ans");
    }

    /** The lines worked out so far, the oldest first. */
    public List<HistoryEntry> history() {
        return Collections.unmodifiableList(history);
    }

    /** Works out "1 + 2", or "x = 1 + 2", which also keeps the result as x. */
    public double evaluate(String expression) {
        List<Token> tokens = Tokenizer.tokenize(expression);
        String name = tokens.get(0).text();
        boolean assigns = tokens.size() > 2 && tokens.get(0).kind() == TokenKind.NAME && tokens.get(1).text().equals("=");
        if (assigns && isReserved(name)) {
            throw new CalculatorException("'" + name + "' cannot be changed");
        }

        double result = new Parser(assigns ? tokens.subList(2, tokens.size()) : tokens, variables).evaluate();
        if (assigns) {
            variables.put(name, result);
        }

        variables.put("ans", result);
        remember(new HistoryEntry(expression.strip(), result));
        return result;
    }

    /** Adds the last answer to the memory. */
    public void memoryAdd() {
        memory += answer();
    }

    /** Takes the last answer off the memory. */
    public void memorySubtract() {
        memory -= answer();
    }

    public void memoryClear() {
        memory = 0;
    }

    /** Makes the memory the last answer. */
    public double memoryRecall() {
        variables.put("ans", memory);
        return memory;
    }

    public void clearHistory() {
        history.clear();
    }

    private static boolean isReserved(String name) {
        return name.equals("pi") || name.equals("e") || name.equals("ans");
    }

    private void remember(HistoryEntry entry) {
        history.add(entry);
        if (history.size() > HISTORY_LIMIT) {
            history.remove(0);
        }
    }
}

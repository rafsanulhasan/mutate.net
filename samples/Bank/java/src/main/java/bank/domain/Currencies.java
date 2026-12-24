package bank.domain;

import java.util.Map;
import java.util.SortedSet;
import java.util.TreeSet;

/** The currencies the bank holds accounts in. */
public final class Currencies {
    /** The currency of the bank's home market. */
    public static final String DEFAULT = "EUR";

    private static final int DEFAULT_PLACES = 2;

    private static final Map<String, Integer> PLACES = Map.of(
        "EUR", 2,
        "USD", 2,
        "GBP", 2,
        "CHF", 2,
        "JPY", 0,
        "SEK", 2);

    private Currencies() {
    }

    public static boolean isSupported(String code) {
        return PLACES.containsKey(code);
    }

    /** The number of decimals amounts in a currency are rounded to. */
    public static int decimalPlaces(String code) {
        return PLACES.getOrDefault(code, DEFAULT_PLACES);
    }

    /** The supported currencies, in alphabetical order. */
    public static SortedSet<String> all() {
        return new TreeSet<>(PLACES.keySet());
    }
}

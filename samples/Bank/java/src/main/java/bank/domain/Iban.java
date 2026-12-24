package bank.domain;

import java.math.BigInteger;
import java.util.Locale;

/** Builds and checks account numbers in IBAN form. */
public final class Iban {
    private Iban() {
    }

    public static String of(String country, String bank, long number) {
        String prefix = country.toUpperCase(Locale.ROOT);
        String bban = bank.toUpperCase(Locale.ROOT) + String.format(Locale.ROOT, "%010d", number);
        int check = 98 - mod97(bban + prefix + "00");
        return String.format(Locale.ROOT, "%s%02d%s", prefix, check, bban);
    }

    /** Checks the length, the characters and the check digits; spaces are ignored. */
    public static boolean isValid(String iban) {
        String compact = iban.replace(" ", "").toUpperCase(Locale.ROOT);
        if (compact.length() < 15 || compact.length() > 34) {
            return false;
        }

        if (!compact.chars().allMatch(c -> isLetter(c) || isDigit(c))) {
            return false;
        }

        return mod97(compact.substring(4) + compact.substring(0, 4)) == 1;
    }

    /** Reads letters as 10 to 35; the text holds nothing but capital letters and digits. */
    private static int mod97(String text) {
        StringBuilder digits = new StringBuilder();
        for (char c : text.toCharArray()) {
            if (isLetter(c)) {
                digits.append(c - 'A' + 10);
            } else {
                digits.append(c);
            }
        }

        return new BigInteger(digits.toString()).mod(BigInteger.valueOf(97)).intValue();
    }

    private static boolean isLetter(int c) {
        return c >= 'A' && c <= 'Z';
    }

    private static boolean isDigit(int c) {
        return c >= '0' && c <= '9';
    }
}

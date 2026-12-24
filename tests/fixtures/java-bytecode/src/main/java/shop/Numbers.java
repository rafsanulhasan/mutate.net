package shop;

/** Every operator on every kind of number, as each is another instruction. */
public final class Numbers {
    private static final int START = Integer.parseInt("4") + 1;
    private long total = 5;

    public static int ints(int a, int b) {
        int r = a + b * 3;
        r -= a / b;
        r ^= a % b;
        r = (r & 0xFF) | (a >>> 1);
        return r + (a - (b - 7)) + START;
    }

    public long longs(long a, int b) {
        total += a * b;
        total = total - a / 3L + a % 4;
        total = (total << 1) ^ (a >> b);
        total = total & 1023L | 2048L;
        return -total;
    }

    public static float floats(float a, float b) {
        float r = a * b - a / b;
        r = r % 7f + 1.5f;
        return a > b ? r : -r;
    }

    public static double doubles(double a, double b) {
        double r = a * b - a / b;
        r = r % 7.0 + 1.0;
        if (a <= b) {
            r += -2.5;
        }

        return r >= 0 ? r : -r;
    }

    public static int count(int[] values, int limit) {
        int n = 0;
        int i = values.length;
        while (i > 0) {
            i--;
            if (values[i] >= limit) {
                n++;
            }
        }

        return n;
    }

    public static boolean same(Object a, Object b, long c) {
        return a == b || a != null && c == 3L;
    }

    public static String describe(int[] values) {
        StringBuilder text = new StringBuilder("");
        for (int value : new int[] {1, 2}) {
            append(text, value + values.length);
        }

        return text.toString();
    }

    private static void append(StringBuilder text, int value) {
        text.append(value).append(";");
    }
}

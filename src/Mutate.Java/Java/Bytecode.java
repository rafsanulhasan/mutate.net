package mutatenet;

/**
 * What instructions changed by mutate.net call: each computes the original result, or a mutant's when it is on. Without
 * a jump of their own in the project's code, its stack maps stay right. Written by mutate.net; do not edit.
 */
public final class Bytecode {
    private Bytecode() {
    }

    // The operators of a comparison, as the source has them.
    private static final int LT = 0;
    private static final int LE = 1;
    private static final int GT = 2;

    public static int add(int a, int b, int id) {
        return Switch.on(id) ? a - b : a + b;
    }

    public static long add(long a, long b, int id) {
        return Switch.on(id) ? a - b : a + b;
    }

    public static float add(float a, float b, int id) {
        return Switch.on(id) ? a - b : a + b;
    }

    public static double add(double a, double b, int id) {
        return Switch.on(id) ? a - b : a + b;
    }

    public static int sub(int a, int b, int id) {
        return Switch.on(id) ? a + b : a - b;
    }

    public static long sub(long a, long b, int id) {
        return Switch.on(id) ? a + b : a - b;
    }

    public static float sub(float a, float b, int id) {
        return Switch.on(id) ? a + b : a - b;
    }

    public static double sub(double a, double b, int id) {
        return Switch.on(id) ? a + b : a - b;
    }

    public static int mul(int a, int b, int id) {
        return Switch.on(id) ? a / b : a * b;
    }

    public static long mul(long a, long b, int id) {
        return Switch.on(id) ? a / b : a * b;
    }

    public static float mul(float a, float b, int id) {
        return Switch.on(id) ? a / b : a * b;
    }

    public static double mul(double a, double b, int id) {
        return Switch.on(id) ? a / b : a * b;
    }

    public static int div(int a, int b, int id) {
        return Switch.on(id) ? a * b : a / b;
    }

    public static long div(long a, long b, int id) {
        return Switch.on(id) ? a * b : a / b;
    }

    public static float div(float a, float b, int id) {
        return Switch.on(id) ? a * b : a / b;
    }

    public static double div(double a, double b, int id) {
        return Switch.on(id) ? a * b : a / b;
    }

    public static int rem(int a, int b, int id) {
        return Switch.on(id) ? a * b : a % b;
    }

    public static long rem(long a, long b, int id) {
        return Switch.on(id) ? a * b : a % b;
    }

    public static float rem(float a, float b, int id) {
        return Switch.on(id) ? a * b : a % b;
    }

    public static double rem(double a, double b, int id) {
        return Switch.on(id) ? a * b : a % b;
    }

    public static int and(int a, int b, int id) {
        return Switch.on(id) ? a | b : a & b;
    }

    public static long and(long a, long b, int id) {
        return Switch.on(id) ? a | b : a & b;
    }

    public static int or(int a, int b, int id) {
        return Switch.on(id) ? a & b : a | b;
    }

    public static long or(long a, long b, int id) {
        return Switch.on(id) ? a & b : a | b;
    }

    public static int xor(int a, int b, int id) {
        return Switch.on(id) ? a & b : a ^ b;
    }

    public static long xor(long a, long b, int id) {
        return Switch.on(id) ? a & b : a ^ b;
    }

    public static int shl(int a, int b, int id) {
        return Switch.on(id) ? a >> b : a << b;
    }

    public static long shl(long a, int b, int id) {
        return Switch.on(id) ? a >> b : a << b;
    }

    public static int shr(int a, int b, int id) {
        return Switch.on(id) ? a << b : a >> b;
    }

    public static long shr(long a, int b, int id) {
        return Switch.on(id) ? a << b : a >> b;
    }

    public static int ushr(int a, int b, int id) {
        return Switch.on(id) ? a << b : a >>> b;
    }

    public static long ushr(long a, int b, int id) {
        return Switch.on(id) ? a << b : a >>> b;
    }

    public static int neg(int a, int id) {
        return Switch.on(id) ? a : -a;
    }

    public static long neg(long a, int id) {
        return Switch.on(id) ? a : -a;
    }

    public static float neg(float a, int id) {
        return Switch.on(id) ? a : -a;
    }

    public static double neg(double a, int id) {
        return Switch.on(id) ? a : -a;
    }

    /** A constant, or its neighbour: the number after it, or before it for one written with a minus. */
    public static int constant(int a, int other, int id) {
        return Switch.on(id) ? other : a;
    }

    public static long constant(long a, long other, int id) {
        return Switch.on(id) ? other : a;
    }

    public static float constant(float a, float other, int id) {
        return Switch.on(id) ? other : a;
    }

    public static double constant(double a, double other, int id) {
        return Switch.on(id) ? other : a;
    }

    public static String constant(String a, String other, int id) {
        return Switch.on(id) ? other : a;
    }

    public static boolean not(boolean a, int id) {
        return Switch.on(id) != a;
    }

    public static boolean same(int a, int b, int id) {
        return Switch.on(id) != (a == b);
    }

    public static boolean same(Object a, Object b, int id) {
        return Switch.on(id) != (a == b);
    }

    /** The operator with its boundary moved, negated, or as it is. */
    private static int operator(int operator, int boundary, int negated) {
        // < and <= are 0 and 1, > and >= are 2 and 3; not < is >=.
        return Switch.on(boundary) ? operator ^ 1 : Switch.on(negated) ? 3 - operator : operator;
    }

    public static boolean compare(int a, int b, int operator, int boundary, int negated) {
        int o = operator(operator, boundary, negated);
        return o == LT ? a < b : o == LE ? a <= b : o == GT ? a > b : a >= b;
    }

    public static boolean compare(long a, long b, int operator, int boundary, int negated) {
        int o = operator(operator, boundary, negated);
        return o == LT ? a < b : o == LE ? a <= b : o == GT ? a > b : a >= b;
    }

    public static boolean compare(float a, float b, int operator, int boundary, int negated) {
        int o = operator(operator, boundary, negated);
        return o == LT ? a < b : o == LE ? a <= b : o == GT ? a > b : a >= b;
    }

    public static boolean compare(double a, double b, int operator, int boundary, int negated) {
        int o = operator(operator, boundary, negated);
        return o == LT ? a < b : o == LE ? a <= b : o == GT ? a > b : a >= b;
    }
}

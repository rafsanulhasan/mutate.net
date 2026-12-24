package mutatenet;

/** The switch of code instrumented by mutate.net. Written by mutate.net for each run; do not edit. */
public final class Switch {
    /** The active mutant; 0: none; -1: count every mutant reached. */
    public static int active;
    /** Past this many hits of the active mutant, its code most likely runs in an endless loop; 0: no limit. */
    public static int limit;
    public static int hits;
    public static boolean limited;
    /** While active is -1: how often each mutant was reached. */
    public static int[] counts = new int[0];

    private Switch() {
    }

    public static boolean on(int mutant) {
        return active != 0 && isOn(mutant);
    }

    private static boolean isOn(int mutant) {
        if (active == mutant) {
            if (limit > 0 && ++hits > limit) {
                limited = true;
                throw new HitLimitReached();
            }

            return true;
        }

        if (active == -1 && mutant < counts.length && counts[mutant] != Integer.MAX_VALUE) {
            counts[mutant]++;
        }

        return false;
    }

    /** Makes a value a statement, where Java takes no other expression. */
    public static void use(int value) {
    }

    public static void use(long value) {
    }

    public static void use(float value) {
    }

    public static void use(double value) {
    }

    public static void use(Object value) {
    }

    /** An Error, so that "catch (Exception e)" does not end it; the next hit throws again. */
    public static final class HitLimitReached extends Error {
        private static final long serialVersionUID = 1L;

        HitLimitReached() {
            super("mutate.net: hit limit reached", null, false, false);
        }
    }
}

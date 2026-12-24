package shop;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertTrue;

import org.junit.jupiter.api.Test;

class NumbersTest {
    @Test
    void ints() {
        assertEquals(83, Numbers.ints(29, 5));
    }

    @Test
    void longs() {
        assertEquals(-2165, new Numbers().longs(30, 2));
    }

    @Test
    void fractions() {
        assertEquals(6.0f, Numbers.floats(3f, 2f), 0.001f);
        assertEquals(-2.5f, Numbers.floats(1f, 1f) - 1f, 0.001f);
        assertEquals(5.5, Numbers.doubles(3, 2), 0.001);
        assertEquals(1.5, Numbers.doubles(1, 1), 0.001);
        assertEquals(1.0, Numbers.doubles(Double.POSITIVE_INFINITY, 1) > 0 ? 0 : 1, 0.001);
    }

    @Test
    void counts() {
        assertEquals(2, Numbers.count(new int[] {1, 5, 6}, 5));
    }

    @Test
    void compares() {
        assertTrue(Numbers.same(null, null, 1));
        assertTrue(Numbers.same("a", "b", 3));
        assertFalse(Numbers.same("a", "b", 4));
        assertFalse(Numbers.same(null, "b", 3));
    }

    @Test
    void describes() {
        assertEquals("2;3;", Numbers.describe(new int[] {9}));
    }
}

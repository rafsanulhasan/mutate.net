package calculator;

import static calculator.Errors.assertFails;
import static org.junit.jupiter.api.Assertions.assertEquals;

import java.util.List;
import org.junit.jupiter.api.Test;

class StatisticsTest {
    @Test
    void sumsAndAverages() {
        assertEquals(10, Statistics.sum(List.of(1.0, 2.0, 3.0, 4.0)));
        assertEquals(0, Statistics.sum(List.of()));
        assertEquals(2.5, Statistics.mean(List.of(1.0, 2.0, 3.0, 4.0)));
    }

    @Test
    void theMedianIsTheMiddleOrTheMeanOfTheTwoMiddleValues() {
        assertEquals(3, Statistics.median(List.of(5.0, 3.0, 1.0)));
        assertEquals(4, Statistics.median(List.of(9.0, 1.0, 3.0, 5.0)));
    }

    @Test
    void measuresSpread() {
        List<Double> values = List.of(2.0, 4.0, 4.0, 4.0, 5.0, 5.0, 7.0, 9.0);
        assertEquals(4, Statistics.variance(values));
        assertEquals(2, Statistics.standardDeviation(values));
    }

    @Test
    void findsTheEnds() {
        assertEquals(-1, Statistics.smallest(List.of(2.0, -1.0, 4.0)));
        assertEquals(4, Statistics.largest(List.of(2.0, 4.0, -1.0)));
    }

    @Test
    void needsValues() {
        assertFails(() -> Statistics.mean(List.of()));
        assertFails(() -> Statistics.median(List.of()));
        assertFails(() -> Statistics.variance(List.of()));
        assertFails(() -> Statistics.smallest(List.of()));
        assertFails(() -> Statistics.largest(List.of()));
    }
}

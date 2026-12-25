package shop;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNotEquals;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.util.List;
import org.junit.jupiter.api.Test;
import org.mapstruct.factory.Mappers;

class ShopTest {
    private final Prices prices = new Prices(10);

    @Test
    void itemsAreEqualByName() {
        assertEquals(new Item("a"), new Item("a"));
        assertNotEquals(new Item("a"), new Item("b"));
        assertNotEquals(new Item("a"), "a");
    }

    @Test
    void anItemNeedsAName() {
        assertThrows(NullPointerException.class, () -> new Item(null));
    }

    @Test
    void anItemHasText() {
        assertEquals("a0", new Item("a").toString());
    }

    @Test
    void mapsOrders() {
        assertEquals(new OrderView("me", 3), Mappers.getMapper(OrderMapper.class).view(new Order("me", 3)));
        assertNull(Mappers.getMapper(OrderMapper.class).view(null));
    }

    @Test
    void takesTheDiscount() {
        assertEquals(180, prices.price(20, 10));
        assertEquals(20, prices.price(2, 10));
        assertEquals(200, new Prices(0).price(20, 10));
    }

    @Test
    void adds() {
        assertEquals(6, prices.sum(List.of(1, 2, 3)));
        assertEquals(6, prices.nested(5, 2, 3));
        assertEquals(42, prices.flags(5) - 2);
    }

    @Test
    void compares() {
        assertTrue(prices.half(0.25));
        assertFalse(prices.half(Double.NaN));
        assertTrue(prices.isFree("FREE"));
        assertTrue(prices.always());
    }

    @Test
    void countsChanges() {
        assertEquals(1, prices.change().getChanges());
    }

    @Test
    void finds() {
        assertEquals(1, prices.find(new int[] {7, 8}, 8));
        assertEquals(-1, prices.find(new int[] {7, 8}, 9));
        assertEquals("open", prices.label(true));
    }
}

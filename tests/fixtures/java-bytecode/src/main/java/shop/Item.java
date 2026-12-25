package shop;

import lombok.Data;
import lombok.NonNull;

/** Lombok writes the constructor, getters, setters, equals and hashCode. */
@Data
public class Item {
    @NonNull private final String name;
    private int count;
    @Deprecated private int spare = 2 + Integer.parseInt("3");

    @Override public String toString() { return name + count * 2; }
}

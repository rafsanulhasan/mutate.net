package bank.domain;

/** The terms a customer gets on a product. */
public enum ProductTier {
    BRONZE("Bronze"),
    SILVER("Silver"),
    GOLD("Gold");

    private final String label;

    ProductTier(String label) {
        this.label = label;
    }

    public String label() {
        return label;
    }
}

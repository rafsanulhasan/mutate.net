package bank.domain;

/** How closely a customer is watched, from low to high. */
public enum RiskRating {
    LOW,
    MEDIUM,
    HIGH,
    PROHIBITED;

    public boolean isAtLeast(RiskRating other) {
        return compareTo(other) >= 0;
    }

    /** The next higher rating. */
    public RiskRating raised() {
        return values()[ordinal() + 1];
    }
}

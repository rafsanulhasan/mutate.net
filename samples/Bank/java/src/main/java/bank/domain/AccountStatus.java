package bank.domain;

/** Tells whether an account takes bookings. */
public enum AccountStatus {
    OPEN("Open"),
    FROZEN("Frozen"),
    CLOSED("Closed");

    private final String label;

    AccountStatus(String label) {
        this.label = label;
    }

    public String label() {
        return label;
    }
}

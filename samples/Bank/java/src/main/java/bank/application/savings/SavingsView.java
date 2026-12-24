package bank.application.savings;

/** A contract as text, for a screen or a letter. */
public record SavingsView(String reference, String amount, String rate, String tier, String term, String status) {
}

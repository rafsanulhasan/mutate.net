package bank.application.checking;

/** A contract as text, for a screen or a letter. */
public record CheckingView(String reference, String amount, String rate, String tier, String term, String status) {
}

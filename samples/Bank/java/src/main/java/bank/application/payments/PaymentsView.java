package bank.application.payments;

/** A contract as text, for a screen or a letter. */
public record PaymentsView(String reference, String amount, String rate, String tier, String term, String status) {
}

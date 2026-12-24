package bank.application.fraud;

/** A contract as text, for a screen or a letter. */
public record FraudView(String reference, String amount, String rate, String tier, String term, String status) {
}

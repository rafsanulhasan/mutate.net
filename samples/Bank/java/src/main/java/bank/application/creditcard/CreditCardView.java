package bank.application.creditcard;

/** A contract as text, for a screen or a letter. */
public record CreditCardView(String reference, String amount, String rate, String tier, String term, String status) {
}

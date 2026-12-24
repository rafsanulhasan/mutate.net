package bank.application.foreignexchange;

/** A contract as text, for a screen or a letter. */
public record ForeignExchangeView(String reference, String amount, String rate, String tier, String term, String status) {
}

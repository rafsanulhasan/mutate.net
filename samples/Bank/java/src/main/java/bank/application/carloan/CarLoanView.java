package bank.application.carloan;

/** A contract as text, for a screen or a letter. */
public record CarLoanView(String reference, String amount, String rate, String tier, String term, String status) {
}

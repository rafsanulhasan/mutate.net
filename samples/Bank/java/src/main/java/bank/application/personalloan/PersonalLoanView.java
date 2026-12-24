package bank.application.personalloan;

/** A contract as text, for a screen or a letter. */
public record PersonalLoanView(String reference, String amount, String rate, String tier, String term, String status) {
}

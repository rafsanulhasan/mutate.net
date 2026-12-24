package bank.application.compliance;

/** A contract as text, for a screen or a letter. */
public record ComplianceView(String reference, String amount, String rate, String tier, String term, String status) {
}

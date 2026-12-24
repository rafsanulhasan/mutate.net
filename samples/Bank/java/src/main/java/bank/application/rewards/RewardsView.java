package bank.application.rewards;

/** A contract as text, for a screen or a letter. */
public record RewardsView(String reference, String amount, String rate, String tier, String term, String status) {
}

package bank.application.transfers;

import java.math.BigDecimal;
import java.util.UUID;

/** Asks to move an amount, in the currency of the account it leaves. */
public record TransferRequest(UUID from, UUID to, BigDecimal amount, String reference, boolean instant) {
}

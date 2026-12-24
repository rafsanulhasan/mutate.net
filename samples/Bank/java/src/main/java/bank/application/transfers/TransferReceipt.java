package bank.application.transfers;

import java.math.BigDecimal;
import java.util.UUID;

/** What a transfer booked. */
public record TransferReceipt(UUID id, BigDecimal debited, BigDecimal credited, BigDecimal fee, BigDecimal rate) {
}

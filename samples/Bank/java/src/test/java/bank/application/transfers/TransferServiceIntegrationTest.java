package bank.application.transfers;

import static bank.Amounts.assertAmount;
import static bank.BankFixture.require;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertTrue;

import bank.BankFixture;
import bank.domain.Account;
import bank.domain.Customer;
import bank.domain.Result;
import bank.domain.Segment;
import java.math.BigDecimal;
import java.util.List;
import java.util.UUID;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.junit.jupiter.params.provider.ValueSource;

@Tag("integration")
class TransferServiceIntegrationTest {
    private final BankFixture fixture = BankFixture.seeded();
    private final TransferService transfers = fixture.bank().transfers();
    private Account from;
    private Account to;

    /** Opens two accounts of one customer, the first one funded. */
    private void openPair(Customer customer, String fromCurrency, String toCurrency, String balance) {
        from = fixture.newAccount(customer.id(), fromCurrency, balance, "0");
        to = fixture.newAccount(customer.id(), toCurrency, "0", "0");
    }

    private void openPair(String fromCurrency, String toCurrency, String balance) {
        openPair(fixture.newCustomer(), fromCurrency, toCurrency, balance);
    }

    private TransferRequest request(String amount, String reference, boolean instant) {
        return new TransferRequest(from.id(), to.id(), new BigDecimal(amount), reference, instant);
    }

    private Result<TransferReceipt> transfer(String amount, String reference) {
        return transfers.transfer(request(amount, reference, false));
    }

    @Test
    void aTransferMovesTheAmount() {
        openPair("EUR", "EUR", "1000");
        TransferReceipt receipt = require(transfer("300", "rent"));
        assertAmount("700", from.balance());
        assertAmount("300", to.balance());
        assertAmount("0", receipt.fee());
        assertAmount("1", receipt.rate());
    }

    @Test
    void instantTransfersCostAFee() {
        openPair("EUR", "EUR", "1000");
        TransferReceipt receipt = require(transfers.transfer(request("100", "now", true)));
        assertAmount("0.50", receipt.fee());
        assertAmount("899.50", from.balance());
    }

    @ParameterizedTest
    @CsvSource({"EUR, USD, 1000, 1086.96, 2.50", "GBP, EUR, 200, 234.00, 2.00", "EUR, JPY, 100, 16393, 2.00"})
    void crossCurrencyTransfersConvertAndCharge(
        String fromCurrency, String toCurrency, String amount, String credited, String fee) {
        openPair(fromCurrency, toCurrency, "5000");
        TransferReceipt receipt = require(transfer(amount, "fx"));
        assertAmount(credited, to.balance());
        assertAmount(fee, receipt.fee());
    }

    @ParameterizedTest
    @ValueSource(strings = {"", "   "})
    void aReferenceIsRequired(String reference) {
        openPair("EUR", "EUR", "0");
        assertTrue(transfer("1", reference).hasError("reference.invalid"));
    }

    @Test
    void sameAccountUnknownAccountAndInsufficientFundsAreRefused() {
        openPair("EUR", "EUR", "50");
        BigDecimal one = BigDecimal.ONE;
        assertTrue(transfers.transfer(new TransferRequest(from.id(), from.id(), one, "x", false)).hasError("transfer.sameAccount"));
        assertTrue(transfers.transfer(new TransferRequest(from.id(), UUID.randomUUID(), one, "x", false)).hasError("account.notFound"));
        assertTrue(transfer("50.01", "x").hasError("funds.insufficient"));
        assertTrue(transfer("0", "x").hasError("amount.positive"));
    }

    @Test
    void anAmountThatConvertsToNothingIsRefused() {
        openPair("JPY", "EUR", "100");
        assertTrue(transfer("0.50", "fx").hasError("amount.tooSmall"));
        assertAmount("100", from.balance());
    }

    @Test
    void largeTransfersOfHighRiskCustomersNeedReview() {
        openPair(fixture.newCustomer("PT", Segment.RETAIL, "0"), "EUR", "EUR", "20000");
        assertTrue(transfer("15000", "big").hasError("transfer.review"));
        require(transfer("14999", "big"));
    }

    @Test
    void aBatchRunsInstantTransfersFirstAndSmallestFirst() {
        openPair("EUR", "EUR", "100");
        List<Result<TransferReceipt>> results =
            transfers.batch(List.of(request("60", "a", false), request("30", "b", true), request("50", "c", false)));
        assertEquals(List.of(true, true, false), results.stream().map(Result::isSuccess).toList());
        assertAmount("19.50", from.balance());
    }
}

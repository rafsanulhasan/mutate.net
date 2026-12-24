package bank;

import bank.application.MonthEndParticipant;
import bank.application.ProductContract;
import bank.application.ProductRequest;
import bank.application.carloan.CarLoanMapper;
import bank.application.carloan.CarLoanService;
import bank.application.checking.CheckingMapper;
import bank.application.checking.CheckingService;
import bank.application.compliance.ComplianceMapper;
import bank.application.compliance.ComplianceService;
import bank.application.creditcard.CreditCardMapper;
import bank.application.creditcard.CreditCardService;
import bank.application.foreignexchange.ForeignExchangeMapper;
import bank.application.foreignexchange.ForeignExchangeService;
import bank.application.fraud.FraudMapper;
import bank.application.fraud.FraudService;
import bank.application.mortgage.MortgageMapper;
import bank.application.mortgage.MortgageService;
import bank.application.payments.PaymentsMapper;
import bank.application.payments.PaymentsService;
import bank.application.personalloan.PersonalLoanMapper;
import bank.application.personalloan.PersonalLoanService;
import bank.application.rewards.RewardsMapper;
import bank.application.rewards.RewardsService;
import bank.application.savings.SavingsMapper;
import bank.application.savings.SavingsService;
import bank.application.termdeposit.TermDepositMapper;
import bank.application.termdeposit.TermDepositService;
import bank.domain.ProductTier;
import bank.domain.Result;
import java.math.BigDecimal;
import java.time.LocalDate;
import java.util.List;
import java.util.Map;
import java.util.function.BiFunction;
import java.util.function.Function;
import java.util.function.Supplier;

/** One product through its public services, so that a journey can be told once and run for all twelve. */
record Product(
    MonthEndParticipant service,
    Function<ProductRequest, Result<ProductContract>> open,
    Supplier<BigDecimal> portfolio,
    Supplier<Map<ProductTier, Integer>> tierMix,
    BiFunction<List<ProductContract>, LocalDate, List<String>> show) {

    static Product of(String code, Bank bank) {
        return switch (code) {
            case SavingsService.PRODUCT_CODE -> new Product(
                bank.savings(),
                bank.savings()::open,
                bank.savings()::portfolio,
                bank.savings()::tierMix,
                (contracts, today) -> SavingsMapper.toViews(contracts, today).stream()
                    .map(v -> line(v.reference(), v.amount(), v.rate(), v.tier(), v.term(), v.status()))
                    .toList());
            case CheckingService.PRODUCT_CODE -> new Product(
                bank.checking(),
                bank.checking()::open,
                bank.checking()::portfolio,
                bank.checking()::tierMix,
                (contracts, today) -> CheckingMapper.toViews(contracts, today).stream()
                    .map(v -> line(v.reference(), v.amount(), v.rate(), v.tier(), v.term(), v.status()))
                    .toList());
            case TermDepositService.PRODUCT_CODE -> new Product(
                bank.termDeposit(),
                bank.termDeposit()::open,
                bank.termDeposit()::portfolio,
                bank.termDeposit()::tierMix,
                (contracts, today) -> TermDepositMapper.toViews(contracts, today).stream()
                    .map(v -> line(v.reference(), v.amount(), v.rate(), v.tier(), v.term(), v.status()))
                    .toList());
            case RewardsService.PRODUCT_CODE -> new Product(
                bank.rewards(),
                bank.rewards()::open,
                bank.rewards()::portfolio,
                bank.rewards()::tierMix,
                (contracts, today) -> RewardsMapper.toViews(contracts, today).stream()
                    .map(v -> line(v.reference(), v.amount(), v.rate(), v.tier(), v.term(), v.status()))
                    .toList());
            case MortgageService.PRODUCT_CODE -> new Product(
                bank.mortgage(),
                bank.mortgage()::open,
                bank.mortgage()::portfolio,
                bank.mortgage()::tierMix,
                (contracts, today) -> MortgageMapper.toViews(contracts, today).stream()
                    .map(v -> line(v.reference(), v.amount(), v.rate(), v.tier(), v.term(), v.status()))
                    .toList());
            case PersonalLoanService.PRODUCT_CODE -> new Product(
                bank.personalLoan(),
                bank.personalLoan()::open,
                bank.personalLoan()::portfolio,
                bank.personalLoan()::tierMix,
                (contracts, today) -> PersonalLoanMapper.toViews(contracts, today).stream()
                    .map(v -> line(v.reference(), v.amount(), v.rate(), v.tier(), v.term(), v.status()))
                    .toList());
            case CarLoanService.PRODUCT_CODE -> new Product(
                bank.carLoan(),
                bank.carLoan()::open,
                bank.carLoan()::portfolio,
                bank.carLoan()::tierMix,
                (contracts, today) -> CarLoanMapper.toViews(contracts, today).stream()
                    .map(v -> line(v.reference(), v.amount(), v.rate(), v.tier(), v.term(), v.status()))
                    .toList());
            case CreditCardService.PRODUCT_CODE -> new Product(
                bank.creditCard(),
                bank.creditCard()::open,
                bank.creditCard()::portfolio,
                bank.creditCard()::tierMix,
                (contracts, today) -> CreditCardMapper.toViews(contracts, today).stream()
                    .map(v -> line(v.reference(), v.amount(), v.rate(), v.tier(), v.term(), v.status()))
                    .toList());
            case PaymentsService.PRODUCT_CODE -> new Product(
                bank.payments(),
                bank.payments()::open,
                bank.payments()::portfolio,
                bank.payments()::tierMix,
                (contracts, today) -> PaymentsMapper.toViews(contracts, today).stream()
                    .map(v -> line(v.reference(), v.amount(), v.rate(), v.tier(), v.term(), v.status()))
                    .toList());
            case FraudService.PRODUCT_CODE -> new Product(
                bank.fraud(),
                bank.fraud()::open,
                bank.fraud()::portfolio,
                bank.fraud()::tierMix,
                (contracts, today) -> FraudMapper.toViews(contracts, today).stream()
                    .map(v -> line(v.reference(), v.amount(), v.rate(), v.tier(), v.term(), v.status()))
                    .toList());
            case ForeignExchangeService.PRODUCT_CODE -> new Product(
                bank.foreignExchange(),
                bank.foreignExchange()::open,
                bank.foreignExchange()::portfolio,
                bank.foreignExchange()::tierMix,
                (contracts, today) -> ForeignExchangeMapper.toViews(contracts, today).stream()
                    .map(v -> line(v.reference(), v.amount(), v.rate(), v.tier(), v.term(), v.status()))
                    .toList());
            case ComplianceService.PRODUCT_CODE -> new Product(
                bank.compliance(),
                bank.compliance()::open,
                bank.compliance()::portfolio,
                bank.compliance()::tierMix,
                (contracts, today) -> ComplianceMapper.toViews(contracts, today).stream()
                    .map(v -> line(v.reference(), v.amount(), v.rate(), v.tier(), v.term(), v.status()))
                    .toList());
            default -> throw new IllegalArgumentException("No product " + code);
        };
    }

    /** A contract as its customer sees it. */
    private static String line(String... fields) {
        return String.join(" | ", fields);
    }
}

package bank;

import bank.application.Clock;
import bank.application.ContractRepository;
import bank.application.accounts.AccountService;
import bank.application.carloan.CarLoanService;
import bank.application.checking.CheckingService;
import bank.application.compliance.ComplianceService;
import bank.application.creditcard.CreditCardService;
import bank.application.customers.CustomerService;
import bank.application.foreignexchange.ForeignExchangeService;
import bank.application.fraud.FraudService;
import bank.application.monthend.MonthEndProcessor;
import bank.application.mortgage.MortgageService;
import bank.application.payments.PaymentsService;
import bank.application.personalloan.PersonalLoanService;
import bank.application.reporting.ReportingService;
import bank.application.rewards.RewardsService;
import bank.application.savings.SavingsService;
import bank.application.statements.StatementService;
import bank.application.termdeposit.TermDepositService;
import bank.application.transfers.TransferService;
import bank.infrastructure.InMemoryAccountRepository;
import bank.infrastructure.InMemoryContractRepository;
import bank.infrastructure.InMemoryCustomerRepository;
import bank.infrastructure.InMemoryLedger;
import bank.infrastructure.InMemoryNotificationSender;
import bank.infrastructure.InfrastructureOptions;
import bank.infrastructure.StaticExchangeRates;
import bank.infrastructure.SystemClock;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** Every service of the bank, over one set of stores in memory. */
public record Bank(
    InMemoryCustomerRepository customerRepository,
    InMemoryAccountRepository accountRepository,
    InMemoryLedger ledger,
    InMemoryNotificationSender notifications,
    Map<String, ContractRepository> contracts,
    AccountService accounts,
    TransferService transfers,
    StatementService statements,
    CustomerService customers,
    MonthEndProcessor monthEnd,
    ReportingService reporting,
    SavingsService savings,
    CheckingService checking,
    TermDepositService termDeposit,
    RewardsService rewards,
    MortgageService mortgage,
    PersonalLoanService personalLoan,
    CarLoanService carLoan,
    CreditCardService creditCard,
    PaymentsService payments,
    FraudService fraud,
    ForeignExchangeService foreignExchange,
    ComplianceService compliance) {

    /** The products, one contract store each. */
    public static final List<String> PRODUCT_CODES = List.of(
        SavingsService.PRODUCT_CODE,
        CheckingService.PRODUCT_CODE,
        TermDepositService.PRODUCT_CODE,
        RewardsService.PRODUCT_CODE,
        MortgageService.PRODUCT_CODE,
        PersonalLoanService.PRODUCT_CODE,
        CarLoanService.PRODUCT_CODE,
        CreditCardService.PRODUCT_CODE,
        PaymentsService.PRODUCT_CODE,
        FraudService.PRODUCT_CODE,
        ForeignExchangeService.PRODUCT_CODE,
        ComplianceService.PRODUCT_CODE);

    /** Makes a bank with empty stores. */
    public static Bank create(InfrastructureOptions options) {
        Clock clock = new SystemClock(options);
        InMemoryCustomerRepository customers = new InMemoryCustomerRepository(options);
        InMemoryAccountRepository accounts = new InMemoryAccountRepository(options);
        InMemoryLedger ledger = new InMemoryLedger(options);
        InMemoryNotificationSender notifications = new InMemoryNotificationSender();
        Map<String, ContractRepository> contracts = new LinkedHashMap<>();
        for (String product : PRODUCT_CODES) {
            contracts.put(product, new InMemoryContractRepository(product, options));
        }

        SavingsService savings = new SavingsService(
            customers, accounts, ledger, contracts.get(SavingsService.PRODUCT_CODE), notifications, clock);
        CheckingService checking = new CheckingService(
            customers, accounts, ledger, contracts.get(CheckingService.PRODUCT_CODE), notifications, clock);
        TermDepositService termDeposit = new TermDepositService(
            customers, accounts, ledger, contracts.get(TermDepositService.PRODUCT_CODE), notifications, clock);
        RewardsService rewards = new RewardsService(
            customers, accounts, ledger, contracts.get(RewardsService.PRODUCT_CODE), notifications, clock);
        MortgageService mortgage = new MortgageService(
            customers, accounts, ledger, contracts.get(MortgageService.PRODUCT_CODE), notifications, clock);
        PersonalLoanService personalLoan = new PersonalLoanService(
            customers, accounts, ledger, contracts.get(PersonalLoanService.PRODUCT_CODE), notifications, clock);
        CarLoanService carLoan = new CarLoanService(
            customers, accounts, ledger, contracts.get(CarLoanService.PRODUCT_CODE), notifications, clock);
        CreditCardService creditCard = new CreditCardService(
            customers, accounts, ledger, contracts.get(CreditCardService.PRODUCT_CODE), notifications, clock);
        PaymentsService payments = new PaymentsService(
            customers, accounts, ledger, contracts.get(PaymentsService.PRODUCT_CODE), notifications, clock);
        FraudService fraud = new FraudService(
            customers, accounts, ledger, contracts.get(FraudService.PRODUCT_CODE), notifications, clock);
        ForeignExchangeService foreignExchange = new ForeignExchangeService(
            customers, accounts, ledger, contracts.get(ForeignExchangeService.PRODUCT_CODE), notifications, clock);
        ComplianceService compliance = new ComplianceService(
            customers, accounts, ledger, contracts.get(ComplianceService.PRODUCT_CODE), notifications, clock);
        MonthEndProcessor monthEnd = new MonthEndProcessor(
            List.of(
                savings,
                checking,
                termDeposit,
                rewards,
                mortgage,
                personalLoan,
                carLoan,
                creditCard,
                payments,
                fraud,
                foreignExchange,
                compliance),
            clock);

        return new Bank(
            customers,
            accounts,
            ledger,
            notifications,
            contracts,
            new AccountService(customers, accounts, ledger, clock),
            new TransferService(accounts, customers, ledger, new StaticExchangeRates(), clock),
            new StatementService(accounts, ledger),
            new CustomerService(customers, accounts, clock),
            monthEnd,
            new ReportingService(List.copyOf(contracts.values()), customers, clock),
            savings,
            checking,
            termDeposit,
            rewards,
            mortgage,
            personalLoan,
            carLoan,
            creditCard,
            payments,
            fraud,
            foreignExchange,
            compliance);
    }
}

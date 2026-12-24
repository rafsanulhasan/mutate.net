<?php

declare(strict_types=1);

namespace Bank;

use Bank\Application\Accounts\AccountService;
use Bank\Application\CarLoan\CarLoanService;
use Bank\Application\Checking\CheckingService;
use Bank\Application\Compliance\ComplianceService;
use Bank\Application\ContractRepository;
use Bank\Application\CreditCard\CreditCardService;
use Bank\Application\Customers\CustomerService;
use Bank\Application\ForeignExchange\ForeignExchangeService;
use Bank\Application\Fraud\FraudService;
use Bank\Application\MonthEnd\MonthEndProcessor;
use Bank\Application\Mortgage\MortgageService;
use Bank\Application\Payments\PaymentsService;
use Bank\Application\PersonalLoan\PersonalLoanService;
use Bank\Application\Reporting\ReportingService;
use Bank\Application\Rewards\RewardsService;
use Bank\Application\Savings\SavingsService;
use Bank\Application\Statements\StatementService;
use Bank\Application\TermDeposit\TermDepositService;
use Bank\Application\Transfers\TransferService;
use Bank\Infrastructure\FixedExchangeRates;
use Bank\Infrastructure\InMemoryAccountRepository;
use Bank\Infrastructure\InMemoryContractRepository;
use Bank\Infrastructure\InMemoryCustomerRepository;
use Bank\Infrastructure\InMemoryLedger;
use Bank\Infrastructure\InMemoryNotificationSender;
use Bank\Infrastructure\Options;
use Bank\Infrastructure\SystemClock;

/** Every service of the bank, over one set of stores in memory. */
final readonly class Bank
{
    /** The products, with a contract store each. */
    public const PRODUCT_CODES = [
        SavingsService::PRODUCT_CODE,
        CheckingService::PRODUCT_CODE,
        TermDepositService::PRODUCT_CODE,
        RewardsService::PRODUCT_CODE,
        MortgageService::PRODUCT_CODE,
        PersonalLoanService::PRODUCT_CODE,
        CarLoanService::PRODUCT_CODE,
        CreditCardService::PRODUCT_CODE,
        PaymentsService::PRODUCT_CODE,
        FraudService::PRODUCT_CODE,
        ForeignExchangeService::PRODUCT_CODE,
        ComplianceService::PRODUCT_CODE,
    ];

    public InMemoryCustomerRepository $customerRepository;
    public InMemoryAccountRepository $accountRepository;
    public InMemoryLedger $ledger;
    public InMemoryNotificationSender $notifications;

    /** @var array<string, ContractRepository> by product code */
    public array $contracts;

    public AccountService $accounts;
    public TransferService $transfers;
    public StatementService $statements;
    public CustomerService $customers;
    public MonthEndProcessor $monthEnd;
    public ReportingService $reporting;

    public SavingsService $savings;
    public CheckingService $checking;
    public TermDepositService $termDeposit;
    public RewardsService $rewards;
    public MortgageService $mortgage;
    public PersonalLoanService $personalLoan;
    public CarLoanService $carLoan;
    public CreditCardService $creditCard;
    public PaymentsService $payments;
    public FraudService $fraud;
    public ForeignExchangeService $foreignExchange;
    public ComplianceService $compliance;

    /** Makes a bank with empty stores. */
    public function __construct(Options $options = new Options())
    {
        $clock = new SystemClock($options);
        $this->customerRepository = new InMemoryCustomerRepository($options);
        $this->accountRepository = new InMemoryAccountRepository($options);
        $this->ledger = new InMemoryLedger($options);
        $this->notifications = new InMemoryNotificationSender();

        $contracts = [];
        foreach (self::PRODUCT_CODES as $product) {
            $contracts[$product] = new InMemoryContractRepository($product, $options);
        }

        $this->contracts = $contracts;

        $this->accounts = new AccountService($this->customerRepository, $this->accountRepository, $this->ledger, $clock);
        $this->transfers = new TransferService($this->accountRepository, $this->customerRepository, $this->ledger, new FixedExchangeRates(), $clock);
        $this->statements = new StatementService($this->accountRepository, $this->ledger);
        $this->customers = new CustomerService($this->customerRepository, $this->accountRepository, $clock);
        $this->reporting = new ReportingService(array_values($contracts), $this->customerRepository, $clock);

        $this->savings = new SavingsService($this->customerRepository, $this->accountRepository, $this->ledger, $contracts[SavingsService::PRODUCT_CODE], $this->notifications, $clock);
        $this->checking = new CheckingService($this->customerRepository, $this->accountRepository, $this->ledger, $contracts[CheckingService::PRODUCT_CODE], $this->notifications, $clock);
        $this->termDeposit = new TermDepositService($this->customerRepository, $this->accountRepository, $this->ledger, $contracts[TermDepositService::PRODUCT_CODE], $this->notifications, $clock);
        $this->rewards = new RewardsService($this->customerRepository, $this->accountRepository, $this->ledger, $contracts[RewardsService::PRODUCT_CODE], $this->notifications, $clock);
        $this->mortgage = new MortgageService($this->customerRepository, $this->accountRepository, $this->ledger, $contracts[MortgageService::PRODUCT_CODE], $this->notifications, $clock);
        $this->personalLoan = new PersonalLoanService($this->customerRepository, $this->accountRepository, $this->ledger, $contracts[PersonalLoanService::PRODUCT_CODE], $this->notifications, $clock);
        $this->carLoan = new CarLoanService($this->customerRepository, $this->accountRepository, $this->ledger, $contracts[CarLoanService::PRODUCT_CODE], $this->notifications, $clock);
        $this->creditCard = new CreditCardService($this->customerRepository, $this->accountRepository, $this->ledger, $contracts[CreditCardService::PRODUCT_CODE], $this->notifications, $clock);
        $this->payments = new PaymentsService($this->customerRepository, $this->accountRepository, $this->ledger, $contracts[PaymentsService::PRODUCT_CODE], $this->notifications, $clock);
        $this->fraud = new FraudService($this->customerRepository, $this->accountRepository, $this->ledger, $contracts[FraudService::PRODUCT_CODE], $this->notifications, $clock);
        $this->foreignExchange = new ForeignExchangeService($this->customerRepository, $this->accountRepository, $this->ledger, $contracts[ForeignExchangeService::PRODUCT_CODE], $this->notifications, $clock);
        $this->compliance = new ComplianceService($this->customerRepository, $this->accountRepository, $this->ledger, $contracts[ComplianceService::PRODUCT_CODE], $this->notifications, $clock);

        $this->monthEnd = new MonthEndProcessor([
            $this->savings,
            $this->checking,
            $this->termDeposit,
            $this->rewards,
            $this->mortgage,
            $this->personalLoan,
            $this->carLoan,
            $this->creditCard,
            $this->payments,
            $this->fraud,
            $this->foreignExchange,
            $this->compliance,
        ], $clock);
    }
}

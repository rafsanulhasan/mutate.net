use std::sync::Arc;

use crate::application::accounts::AccountService;
use crate::application::car_loan::{self, CarLoanService};
use crate::application::checking::{self, CheckingService};
use crate::application::compliance::{self, ComplianceService};
use crate::application::credit_card::{self, CreditCardService};
use crate::application::customers::CustomerService;
use crate::application::foreign_exchange::{self, ForeignExchangeService};
use crate::application::fraud::{self, FraudService};
use crate::application::month_end::MonthEndProcessor;
use crate::application::mortgage::{self, MortgageService};
use crate::application::payments::{self, PaymentsService};
use crate::application::personal_loan::{self, PersonalLoanService};
use crate::application::reporting::ReportingService;
use crate::application::rewards::{self, RewardsService};
use crate::application::savings::{self, SavingsService};
use crate::application::statements::StatementService;
use crate::application::term_deposit::{self, TermDepositService};
use crate::application::transfers::TransferService;
use crate::application::{
    AccountRepository, Clock, ContractRepository, CustomerRepository, Ledger, MonthEndParticipant,
};
use crate::infrastructure::{
    InMemoryAccountRepository, InMemoryContractRepository, InMemoryCustomerRepository,
    InMemoryLedger, InMemoryNotificationSender, InfrastructureOptions, StaticExchangeRates,
    SystemClock,
};

/// The product codes, one contract store each.
const PRODUCT_CODES: [&str; 12] = [
    savings::PRODUCT_CODE,
    checking::PRODUCT_CODE,
    term_deposit::PRODUCT_CODE,
    rewards::PRODUCT_CODE,
    mortgage::PRODUCT_CODE,
    personal_loan::PRODUCT_CODE,
    car_loan::PRODUCT_CODE,
    credit_card::PRODUCT_CODE,
    payments::PRODUCT_CODE,
    fraud::PRODUCT_CODE,
    foreign_exchange::PRODUCT_CODE,
    compliance::PRODUCT_CODE,
];

/// The whole bank: every service, wired over the in-memory infrastructure.
pub struct Bank {
    pub customers: Arc<dyn CustomerRepository>,
    pub accounts: Arc<dyn AccountRepository>,
    pub ledger: Arc<dyn Ledger>,
    pub contracts: Vec<Arc<dyn ContractRepository>>,
    pub notifications: Arc<InMemoryNotificationSender>,
    pub account_service: AccountService,
    pub customer_service: CustomerService,
    pub transfers: TransferService,
    pub statements: StatementService,
    pub savings: Arc<SavingsService>,
    pub checking: Arc<CheckingService>,
    pub term_deposit: Arc<TermDepositService>,
    pub rewards: Arc<RewardsService>,
    pub mortgage: Arc<MortgageService>,
    pub personal_loan: Arc<PersonalLoanService>,
    pub car_loan: Arc<CarLoanService>,
    pub credit_card: Arc<CreditCardService>,
    pub payments: Arc<PaymentsService>,
    pub fraud: Arc<FraudService>,
    pub foreign_exchange: Arc<ForeignExchangeService>,
    pub compliance: Arc<ComplianceService>,
    pub month_end: MonthEndProcessor,
    pub reporting: ReportingService,
}

impl Bank {
    pub fn new(options: InfrastructureOptions) -> Self {
        let clock: Arc<dyn Clock> = Arc::new(SystemClock::new(&options));
        let customers: Arc<dyn CustomerRepository> =
            Arc::new(InMemoryCustomerRepository::new(&options));
        let accounts: Arc<dyn AccountRepository> =
            Arc::new(InMemoryAccountRepository::new(&options));
        let ledger: Arc<dyn Ledger> = Arc::new(InMemoryLedger::new(&options));
        let notifications = Arc::new(InMemoryNotificationSender::default());
        let mut contracts: Vec<Arc<dyn ContractRepository>> = Vec::new();
        for product in PRODUCT_CODES {
            contracts.push(Arc::new(InMemoryContractRepository::new(product, &options)));
        }

        let savings = Arc::new(SavingsService::new(
            customers.clone(),
            accounts.clone(),
            ledger.clone(),
            &contracts,
            notifications.clone(),
            clock.clone(),
        ));
        let checking = Arc::new(CheckingService::new(
            customers.clone(),
            accounts.clone(),
            ledger.clone(),
            &contracts,
            notifications.clone(),
            clock.clone(),
        ));
        let term_deposit = Arc::new(TermDepositService::new(
            customers.clone(),
            accounts.clone(),
            ledger.clone(),
            &contracts,
            notifications.clone(),
            clock.clone(),
        ));
        let rewards = Arc::new(RewardsService::new(
            customers.clone(),
            accounts.clone(),
            ledger.clone(),
            &contracts,
            notifications.clone(),
            clock.clone(),
        ));
        let mortgage = Arc::new(MortgageService::new(
            customers.clone(),
            accounts.clone(),
            ledger.clone(),
            &contracts,
            notifications.clone(),
            clock.clone(),
        ));
        let personal_loan = Arc::new(PersonalLoanService::new(
            customers.clone(),
            accounts.clone(),
            ledger.clone(),
            &contracts,
            notifications.clone(),
            clock.clone(),
        ));
        let car_loan = Arc::new(CarLoanService::new(
            customers.clone(),
            accounts.clone(),
            ledger.clone(),
            &contracts,
            notifications.clone(),
            clock.clone(),
        ));
        let credit_card = Arc::new(CreditCardService::new(
            customers.clone(),
            accounts.clone(),
            ledger.clone(),
            &contracts,
            notifications.clone(),
            clock.clone(),
        ));
        let payments = Arc::new(PaymentsService::new(
            customers.clone(),
            accounts.clone(),
            ledger.clone(),
            &contracts,
            notifications.clone(),
            clock.clone(),
        ));
        let fraud = Arc::new(FraudService::new(
            customers.clone(),
            accounts.clone(),
            ledger.clone(),
            &contracts,
            notifications.clone(),
            clock.clone(),
        ));
        let foreign_exchange = Arc::new(ForeignExchangeService::new(
            customers.clone(),
            accounts.clone(),
            ledger.clone(),
            &contracts,
            notifications.clone(),
            clock.clone(),
        ));
        let compliance = Arc::new(ComplianceService::new(
            customers.clone(),
            accounts.clone(),
            ledger.clone(),
            &contracts,
            notifications.clone(),
            clock.clone(),
        ));
        let participants: Vec<Arc<dyn MonthEndParticipant>> = vec![
            savings.clone(),
            checking.clone(),
            term_deposit.clone(),
            rewards.clone(),
            mortgage.clone(),
            personal_loan.clone(),
            car_loan.clone(),
            credit_card.clone(),
            payments.clone(),
            fraud.clone(),
            foreign_exchange.clone(),
            compliance.clone(),
        ];

        Self {
            account_service: AccountService::new(
                customers.clone(),
                accounts.clone(),
                ledger.clone(),
                clock.clone(),
            ),
            customer_service: CustomerService::new(
                customers.clone(),
                accounts.clone(),
                clock.clone(),
            ),
            transfers: TransferService::new(
                accounts.clone(),
                customers.clone(),
                ledger.clone(),
                Arc::new(StaticExchangeRates),
                clock.clone(),
            ),
            statements: StatementService::new(accounts.clone(), ledger.clone()),
            month_end: MonthEndProcessor::new(participants, clock.clone()),
            reporting: ReportingService::new(contracts.clone(), customers.clone(), clock),
            savings,
            checking,
            term_deposit,
            rewards,
            mortgage,
            personal_loan,
            car_loan,
            credit_card,
            payments,
            fraud,
            foreign_exchange,
            compliance,
            customers,
            accounts,
            ledger,
            contracts,
            notifications,
        }
    }
}

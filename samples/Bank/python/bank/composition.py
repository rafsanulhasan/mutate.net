"""Wires the services to the in-memory infrastructure."""

from bank.application.abstractions import MonthEndParticipant
from bank.application.accounts.service import AccountService
from bank.application.car_loan.calculator import CarLoanCalculator
from bank.application.car_loan.service import CarLoanService
from bank.application.car_loan.validator import CarLoanValidator
from bank.application.checking.calculator import CheckingCalculator
from bank.application.checking.service import CheckingService
from bank.application.checking.validator import CheckingValidator
from bank.application.compliance.calculator import ComplianceCalculator
from bank.application.compliance.service import ComplianceService
from bank.application.compliance.validator import ComplianceValidator
from bank.application.credit_card.calculator import CreditCardCalculator
from bank.application.credit_card.service import CreditCardService
from bank.application.credit_card.validator import CreditCardValidator
from bank.application.customers.service import CustomerService, RegisterCustomerValidator
from bank.application.foreign_exchange.calculator import ForeignExchangeCalculator
from bank.application.foreign_exchange.service import ForeignExchangeService
from bank.application.foreign_exchange.validator import ForeignExchangeValidator
from bank.application.fraud.calculator import FraudCalculator
from bank.application.fraud.service import FraudService
from bank.application.fraud.validator import FraudValidator
from bank.application.month_end.processor import MonthEndProcessor
from bank.application.mortgage.calculator import MortgageCalculator
from bank.application.mortgage.service import MortgageService
from bank.application.mortgage.validator import MortgageValidator
from bank.application.payments.calculator import PaymentsCalculator
from bank.application.payments.service import PaymentsService
from bank.application.payments.validator import PaymentsValidator
from bank.application.personal_loan.calculator import PersonalLoanCalculator
from bank.application.personal_loan.service import PersonalLoanService
from bank.application.personal_loan.validator import PersonalLoanValidator
from bank.application.reporting.service import ReportingService
from bank.application.rewards.calculator import RewardsCalculator
from bank.application.rewards.service import RewardsService
from bank.application.rewards.validator import RewardsValidator
from bank.application.savings.calculator import SavingsCalculator
from bank.application.savings.service import SavingsService
from bank.application.savings.validator import SavingsValidator
from bank.application.statements.service import StatementService
from bank.application.term_deposit.calculator import TermDepositCalculator
from bank.application.term_deposit.service import TermDepositService
from bank.application.term_deposit.validator import TermDepositValidator
from bank.application.transfers.service import TransferService
from bank.infrastructure.options import InfrastructureOptions
from bank.infrastructure.stores import (
    InMemoryAccountRepository,
    InMemoryContractRepository,
    InMemoryCustomerRepository,
    InMemoryLedger,
    InMemoryNotificationSender,
    StaticExchangeRates,
    SystemClock,
)

# The product codes, one contract store each.
PRODUCT_CODES = ("SAV7", "CHE8", "TER11", "REW7", "MOR8", "PER12", "CAR7", "CRE10", "PAY8", "FRA5", "FOR15", "COM10")


class Bank:
    """The whole bank: its stores and the services over them."""

    def __init__(self, options: InfrastructureOptions | None = None) -> None:
        options = options or InfrastructureOptions()
        self.clock = SystemClock(options)
        self.customers = InMemoryCustomerRepository(options)
        self.accounts = InMemoryAccountRepository(options)
        self.ledger = InMemoryLedger(options)
        self.notifications = InMemoryNotificationSender()
        self.rates = StaticExchangeRates()
        self.stores = [InMemoryContractRepository(product, options) for product in PRODUCT_CODES]

        self.account_service = AccountService(self.customers, self.accounts, self.ledger, self.clock)
        self.transfer_service = TransferService(self.accounts, self.customers, self.ledger, self.rates, self.clock)
        self.statement_service = StatementService(self.accounts, self.ledger)
        self.customer_service = CustomerService(self.customers, self.accounts, RegisterCustomerValidator(), self.clock)
        self.reporting_service = ReportingService(self.stores, self.customers, self.clock)

        self.savings = SavingsService(
            self.customers,
            self.accounts,
            self.ledger,
            self.stores,
            SavingsCalculator(),
            SavingsValidator(),
            self.notifications,
            self.clock,
        )
        self.checking = CheckingService(
            self.customers,
            self.accounts,
            self.ledger,
            self.stores,
            CheckingCalculator(),
            CheckingValidator(),
            self.notifications,
            self.clock,
        )
        self.term_deposit = TermDepositService(
            self.customers,
            self.accounts,
            self.ledger,
            self.stores,
            TermDepositCalculator(),
            TermDepositValidator(),
            self.notifications,
            self.clock,
        )
        self.rewards = RewardsService(
            self.customers,
            self.accounts,
            self.ledger,
            self.stores,
            RewardsCalculator(),
            RewardsValidator(),
            self.notifications,
            self.clock,
        )
        self.mortgage = MortgageService(
            self.customers,
            self.accounts,
            self.ledger,
            self.stores,
            MortgageCalculator(),
            MortgageValidator(),
            self.notifications,
            self.clock,
        )
        self.personal_loan = PersonalLoanService(
            self.customers,
            self.accounts,
            self.ledger,
            self.stores,
            PersonalLoanCalculator(),
            PersonalLoanValidator(),
            self.notifications,
            self.clock,
        )
        self.car_loan = CarLoanService(
            self.customers,
            self.accounts,
            self.ledger,
            self.stores,
            CarLoanCalculator(),
            CarLoanValidator(),
            self.notifications,
            self.clock,
        )
        self.credit_card = CreditCardService(
            self.customers,
            self.accounts,
            self.ledger,
            self.stores,
            CreditCardCalculator(),
            CreditCardValidator(),
            self.notifications,
            self.clock,
        )
        self.payments = PaymentsService(
            self.customers,
            self.accounts,
            self.ledger,
            self.stores,
            PaymentsCalculator(),
            PaymentsValidator(),
            self.notifications,
            self.clock,
        )
        self.fraud = FraudService(
            self.customers,
            self.accounts,
            self.ledger,
            self.stores,
            FraudCalculator(),
            FraudValidator(),
            self.notifications,
            self.clock,
        )
        self.foreign_exchange = ForeignExchangeService(
            self.customers,
            self.accounts,
            self.ledger,
            self.stores,
            ForeignExchangeCalculator(),
            ForeignExchangeValidator(),
            self.notifications,
            self.clock,
        )
        self.compliance = ComplianceService(
            self.customers,
            self.accounts,
            self.ledger,
            self.stores,
            ComplianceCalculator(),
            ComplianceValidator(),
            self.notifications,
            self.clock,
        )

        participants: list[MonthEndParticipant] = [
            self.savings,
            self.checking,
            self.term_deposit,
            self.rewards,
            self.mortgage,
            self.personal_loan,
            self.car_loan,
            self.credit_card,
            self.payments,
            self.fraud,
            self.foreign_exchange,
            self.compliance,
        ]
        self.month_end = MonthEndProcessor(participants, self.clock)

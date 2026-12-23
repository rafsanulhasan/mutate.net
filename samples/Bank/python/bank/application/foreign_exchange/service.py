"""Quotes, opens and services ForeignExchange contracts."""

from collections import Counter
from collections.abc import Mapping, Sequence
from dataclasses import dataclass
from datetime import date
from decimal import Decimal
from uuid import UUID, uuid4

from bank.application.abstractions import (
    AccountRepository,
    Clock,
    ContractRepository,
    CustomerRepository,
    Ledger,
    MonthEndParticipant,
    MonthEndResult,
    NotificationSender,
    ProductContract,
)
from bank.application.foreign_exchange.calculator import ForeignExchangeCalculator
from bank.application.foreign_exchange.validator import ForeignExchangeValidator
from bank.application.validation import Decision, ProductRequest, RiskSignals
from bank.domain.accounts import Account, AccountStatus, EntryKind, LedgerEntry
from bank.domain.customers import ProductTier
from bank.domain.formatting import fixed, percent
from bank.domain.products import foreign_exchange_policy
from bank.domain.results import Error, Result

PRODUCT_CODE = "FOR15"


@dataclass(frozen=True)
class ForeignExchangeQuote:
    customer_id: UUID
    amount: Decimal
    term_months: int
    rate: Decimal
    monthly_amount: Decimal
    tier: ProductTier
    manual_review: bool


class ForeignExchangeService(MonthEndParticipant):
    def __init__(
        self,
        customers: CustomerRepository,
        accounts: AccountRepository,
        ledger: Ledger,
        stores: Sequence[ContractRepository],
        calculator: ForeignExchangeCalculator,
        validator: ForeignExchangeValidator,
        notifications: NotificationSender,
        clock: Clock,
    ) -> None:
        self._customers = customers
        self._accounts = accounts
        self._ledger = ledger
        (self._store,) = (s for s in stores if s.product == PRODUCT_CODE)
        self._calculator = calculator
        self._validator = validator
        self._notifications = notifications
        self._clock = clock

    @property
    def product(self) -> str:
        return PRODUCT_CODE

    def quote(self, request: ProductRequest) -> Result[ForeignExchangeQuote]:
        errors = self._validator.validate(request)
        if len(errors) > 0:
            return Result.fail(*errors)
        customer = self._customers.get(request.customer_id)
        if customer is None:
            return Result.fail(Error.not_found("customer"))
        if not foreign_exchange_policy.is_eligible(customer, self._clock.today):
            return Result.fail(Error("customer.notEligible", "The customer may not hold this product."))
        tier = foreign_exchange_policy.tier_for(customer, request.amount)
        review = foreign_exchange_policy.needs_manual_review(customer, request.amount)
        held = self._accounts.by_customer(customer.id)
        age_days = 0 if len(held) == 0 else max((self._clock.today - a.opened_on).days for a in held)
        signals = RiskSignals(request.amount, customer.country != "NL", len(held) == 0, 0, age_days)
        score = self._calculator.score(signals)
        decision = self._calculator.decide(score)
        if decision == Decision.BLOCK:
            return Result.fail(Error("risk.blocked", f"Blocked with a score of {score}."))
        fee = self._calculator.fee(request.amount, customer.country != "NL")
        return Result.ok(
            ForeignExchangeQuote(
                customer.id,
                request.amount,
                request.term_months,
                Decimal(score) / 100,
                fee,
                tier,
                review or decision == Decision.REVIEW,
            )
        )

    def open(self, request: ProductRequest) -> Result[ProductContract]:
        quote = self.quote(request)
        if not quote.is_success:
            return Result.fail(*quote.errors)
        q = quote.value
        if q.manual_review:
            return Result.fail(Error("review.required", "The request needs a manual review."))
        account = Account(uuid4(), request.customer_id, PRODUCT_CODE, request.currency, self._clock.today)
        self._accounts.add(account)
        self._post(account, request.amount, EntryKind.DEPOSIT, "Funding")
        self._post(account, q.monthly_amount, EntryKind.FEE, "Set-up charge")
        contract = ProductContract(
            uuid4(),
            request.customer_id,
            account.id,
            PRODUCT_CODE,
            request.amount,
            request.term_months,
            q.rate,
            q.tier,
            self._clock.today,
        )
        self._store.add(contract)
        self._notifications.send(
            request.customer_id,
            "FOR15.opened",
            {"amount": fixed(request.amount), "rate": percent(q.rate), "tier": q.tier.name.capitalize()},
        )
        return Result.ok(contract)

    def portfolio(self) -> Decimal:
        """The amount of all active contracts."""
        return sum((c.amount for c in self._store.all() if c.is_active_on(self._clock.today)), Decimal(0))

    def tier_mix(self) -> Mapping[ProductTier, int]:
        """How many contracts each tier has."""
        return dict(sorted(Counter(c.tier for c in self._store.all()).items()))

    def apply_month_end(self, month_end: date) -> MonthEndResult:
        credited = Decimal(0)
        charged = Decimal(0)
        count = 0
        active = [c for c in self._store.all() if c.is_active_on(month_end)]
        for contract in sorted(active, key=lambda c: c.starts_on):
            account = self._accounts.get(contract.account_id)
            if account is None or account.status != AccountStatus.OPEN:
                continue
            count += 1
            entries = self._ledger.for_account(account.id)
            volume = sum((e.amount for e in entries if not e.is_credit and e.kind != EntryKind.FEE), Decimal(0))
            fee = self._calculator.fee(volume, False)
            if volume > 0:
                charged += self._post(account, fee, EntryKind.FEE, "Monthly service charge")
        return MonthEndResult(PRODUCT_CODE, count, credited, charged)

    def _post(self, account: Account, amount: Decimal, kind: EntryKind, description: str) -> Decimal:
        """Books an amount, a debit up to what is available, and returns what was booked."""
        is_credit = kind in (EntryKind.DEPOSIT, EntryKind.INTEREST, EntryKind.TRANSFER_IN)
        booked = amount if is_credit else min(amount, account.available)
        if booked <= 0:
            return Decimal(0)
        if is_credit:
            account.credit(booked)
        else:
            account.debit(booked)
        self._ledger.post(
            LedgerEntry(uuid4(), account.id, booked, account.currency, kind, self._clock.now, description)
        )
        return booked

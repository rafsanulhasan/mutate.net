"""Opens accounts and books deposits and withdrawals."""

from collections.abc import Sequence
from dataclasses import dataclass
from datetime import timezone
from decimal import Decimal
from uuid import UUID, uuid4

from bank.application.abstractions import AccountRepository, Clock, CustomerRepository, Ledger
from bank.domain import currencies
from bank.domain.accounts import Account, AccountStatus, EntryKind, LedgerEntry
from bank.domain.customers import RiskRating
from bank.domain.results import Error, Result

DAILY_WITHDRAWAL_LIMIT = Decimal(5000)


@dataclass(frozen=True)
class AccountSummary:
    id: UUID
    product: str
    currency: str
    balance: Decimal
    available: Decimal
    status: AccountStatus


class AccountService:
    def __init__(
        self, customers: CustomerRepository, accounts: AccountRepository, ledger: Ledger, clock: Clock
    ) -> None:
        self._customers = customers
        self._accounts = accounts
        self._ledger = ledger
        self._clock = clock

    def open(self, customer_id: UUID, product: str, currency: str, overdraft: Decimal = Decimal(0)) -> Result[Account]:
        customer = self._customers.get(customer_id)
        if customer is None:
            return Result.fail(Error.not_found("customer"))
        if not currencies.is_supported(currency):
            return Result.fail(Error("currency.unsupported", f"{currency} is not supported."))
        if overdraft > 0 and (customer.risk >= RiskRating.HIGH or not customer.is_adult_on(self._clock.today)):
            return Result.fail(Error("overdraft.notAllowed", "No overdraft for this customer."))
        existing = self._accounts.by_customer(customer_id)
        if sum(a.status != AccountStatus.CLOSED for a in existing) >= 10:
            return Result.fail(Error("account.tooMany", "A customer may hold at most 10 open accounts."))
        account = Account(uuid4(), customer_id, product, currency, self._clock.today, overdraft)
        self._accounts.add(account)
        return Result.ok(account)

    def deposit(self, account_id: UUID, amount: Decimal, description: str) -> Result[Decimal]:
        if amount <= 0:
            return Result.fail(Error("amount.positive", "The amount must be positive."))
        account = self._accounts.get(account_id)
        if account is None:
            return Result.fail(Error.not_found("account"))
        if account.status != AccountStatus.OPEN:
            return Result.fail(Error("account.notOpen", f"The account is {account.status.value}."))
        account.credit(amount)
        self._ledger.post(
            LedgerEntry(uuid4(), account.id, amount, account.currency, EntryKind.DEPOSIT, self._clock.now, description)
        )
        return Result.ok(account.balance)

    def withdraw(self, account_id: UUID, amount: Decimal, description: str) -> Result[Decimal]:
        if amount <= 0:
            return Result.fail(Error("amount.positive", "The amount must be positive."))
        account = self._accounts.get(account_id)
        if account is None:
            return Result.fail(Error.not_found("account"))
        if account.status != AccountStatus.OPEN:
            return Result.fail(Error("account.notOpen", f"The account is {account.status.value}."))
        withdrawn = sum(
            (
                e.amount
                for e in self._ledger.for_account(account_id)
                if e.kind == EntryKind.WITHDRAWAL and e.booked_at.astimezone(timezone.utc).date() == self._clock.today
            ),
            Decimal(0),
        )
        if withdrawn + amount > DAILY_WITHDRAWAL_LIMIT:
            return Result.fail(Error("limit.daily", f"The daily limit of {DAILY_WITHDRAWAL_LIMIT} would be exceeded."))
        if amount > account.available:
            return Result.fail(Error("funds.insufficient", f"Only {account.available} is available."))
        account.debit(amount)
        self._ledger.post(
            LedgerEntry(
                uuid4(), account.id, amount, account.currency, EntryKind.WITHDRAWAL, self._clock.now, description
            )
        )
        return Result.ok(account.balance)

    def summaries(self, customer_id: UUID) -> Sequence[AccountSummary]:
        """The accounts that are not closed, by product and then the largest balance."""
        held = [a for a in self._accounts.by_customer(customer_id) if a.status != AccountStatus.CLOSED]
        return [
            AccountSummary(a.id, a.product, a.currency, a.balance, a.available, a.status)
            for a in sorted(held, key=lambda a: (a.product, -a.balance))
        ]

    def close(self, account_id: UUID) -> Result[bool]:
        account = self._accounts.get(account_id)
        if account is None:
            return Result.fail(Error.not_found("account"))
        if account.balance != 0:
            return Result.fail(Error("account.notEmpty", "Empty the account before closing it."))
        account.close()
        return Result.ok(True)

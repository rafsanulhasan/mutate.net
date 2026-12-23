"""Moves money between accounts, across currencies, with fees and limits."""

from collections.abc import Iterable, Sequence
from dataclasses import dataclass
from decimal import Decimal
from uuid import UUID, uuid4

from bank.application.abstractions import AccountRepository, Clock, CustomerRepository, ExchangeRates, Ledger
from bank.domain import currencies
from bank.domain.accounts import Account, AccountStatus, EntryKind, LedgerEntry
from bank.domain.customers import RiskRating
from bank.domain.results import Error, Result

INSTANT_FEE = Decimal("0.50")
FOREIGN_FEE_RATE = Decimal("0.0025")
MINIMUM_FOREIGN_FEE = Decimal("2.00")
LARGE_TRANSFER = Decimal(15_000)


@dataclass(frozen=True)
class TransferRequest:
    from_id: UUID
    to_id: UUID
    amount: Decimal
    reference: str
    instant: bool = False


@dataclass(frozen=True)
class TransferReceipt:
    id: UUID
    debited: Decimal
    credited: Decimal
    fee: Decimal
    rate: Decimal


class TransferService:
    def __init__(
        self,
        accounts: AccountRepository,
        customers: CustomerRepository,
        ledger: Ledger,
        rates: ExchangeRates,
        clock: Clock,
    ) -> None:
        self._accounts = accounts
        self._customers = customers
        self._ledger = ledger
        self._rates = rates
        self._clock = clock

    def transfer(self, request: TransferRequest) -> Result[TransferReceipt]:
        if request.amount <= 0:
            return Result.fail(Error("amount.positive", "The amount must be positive."))
        if request.from_id == request.to_id:
            return Result.fail(Error("transfer.sameAccount", "Pick two different accounts."))
        if not request.reference.strip() or len(request.reference) > 140:
            return Result.fail(Error("reference.invalid", "A reference of 1 to 140 characters is required."))

        source = self._accounts.get(request.from_id)
        target = self._accounts.get(request.to_id)
        if source is None or target is None:
            return Result.fail(Error.not_found("account"))
        if source.status != AccountStatus.OPEN or target.status != AccountStatus.OPEN:
            return Result.fail(Error("account.notOpen", "Both accounts must be open."))
        owner = self._customers.get(source.customer_id)
        if owner is None:
            return Result.fail(Error.not_found("customer"))
        if request.amount >= LARGE_TRANSFER and owner.risk >= RiskRating.HIGH:
            return Result.fail(Error("transfer.review", "Large transfers of high-risk customers need a review."))

        rate = Decimal(1)
        fee = INSTANT_FEE if request.instant else Decimal(0)
        if source.currency != target.currency:
            quoted = self._rates.rate(source.currency, target.currency)
            if quoted is None:
                return Result.fail(Error("fx.unavailable", f"No rate for {source.currency}/{target.currency}."))
            rate = quoted
            fee += max(MINIMUM_FOREIGN_FEE, round(request.amount * FOREIGN_FEE_RATE, 2))
        debit = request.amount + fee
        if debit > source.available:
            return Result.fail(Error("funds.insufficient", f"Only {source.available} is available."))

        credit = round(request.amount * rate, currencies.decimal_places(target.currency))
        if credit <= 0:
            return Result.fail(Error("amount.tooSmall", f"The amount is nothing in {target.currency}."))
        source.debit(debit)
        target.credit(credit)
        self._post(source, request.amount, EntryKind.TRANSFER_OUT, request.reference)
        if fee > 0:
            self._post(source, fee, EntryKind.FEE, "Transfer fee")
        self._post(target, credit, EntryKind.TRANSFER_IN, request.reference)
        return Result.ok(TransferReceipt(uuid4(), debit, credit, fee, rate))

    def batch(self, requests: Iterable[TransferRequest]) -> Sequence[Result[TransferReceipt]]:
        """Instant transfers first, and then the smallest first."""
        return [self.transfer(request) for request in sorted(requests, key=lambda r: (not r.instant, r.amount))]

    def _post(self, account: Account, amount: Decimal, kind: EntryKind, description: str) -> None:
        self._ledger.post(
            LedgerEntry(uuid4(), account.id, amount, account.currency, kind, self._clock.now, description)
        )

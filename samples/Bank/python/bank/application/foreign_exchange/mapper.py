"""ForeignExchange contracts as the front ends show them."""

from collections.abc import Iterable, Sequence
from dataclasses import dataclass
from datetime import date

from bank.application.abstractions import ProductContract
from bank.domain.formatting import grouped, percent


@dataclass(frozen=True)
class ForeignExchangeView:
    reference: str
    amount: str
    rate: str
    tier: str
    term: str
    status: str


def to_view(contract: ProductContract, today: date) -> ForeignExchangeView:
    status = "active" if contract.is_active_on(today) else "pending" if today < contract.starts_on else "ended"
    return ForeignExchangeView(
        f"FOR15-{contract.id.hex[:8].upper()}",
        grouped(contract.amount),
        percent(contract.rate),
        contract.tier.name.lower(),
        _term(contract.term_months),
        status,
    )


def to_views(contracts: Iterable[ProductContract], today: date) -> Sequence[ForeignExchangeView]:
    """The largest contracts first."""
    return [to_view(c, today) for c in sorted(contracts, key=lambda c: (-c.amount, c.starts_on))]


def _term(months: int) -> str:
    match months:
        case 0:
            return "open-ended"
        case 1:
            return "1 month"
        case _ if months < 12:
            return f"{months} months"
        case _ if months % 12 == 0:
            return f"{months // 12} years"
        case _:
            return f"{months // 12} years {months % 12} months"

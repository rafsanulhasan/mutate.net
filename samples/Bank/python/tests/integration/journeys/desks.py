"""Every product through its public services, so that a journey can be told once and run for all twelve."""

from collections.abc import Callable, Iterable, Mapping, Sequence
from dataclasses import dataclass
from datetime import date
from decimal import Decimal
from typing import Protocol

from bank.application.abstractions import MonthEndResult, ProductContract
from bank.application.car_loan import mapper as car_loan_mapper
from bank.application.checking import mapper as checking_mapper
from bank.application.compliance import mapper as compliance_mapper
from bank.application.credit_card import mapper as credit_card_mapper
from bank.application.foreign_exchange import mapper as foreign_exchange_mapper
from bank.application.fraud import mapper as fraud_mapper
from bank.application.mortgage import mapper as mortgage_mapper
from bank.application.payments import mapper as payments_mapper
from bank.application.personal_loan import mapper as personal_loan_mapper
from bank.application.rewards import mapper as rewards_mapper
from bank.application.savings import mapper as savings_mapper
from bank.application.term_deposit import mapper as term_deposit_mapper
from bank.application.validation import ProductRequest
from bank.composition import Bank
from bank.domain.customers import ProductTier
from bank.domain.results import Result


class ProductService(Protocol):
    def open(self, request: ProductRequest) -> Result[ProductContract]: ...

    def portfolio(self) -> Decimal: ...

    def tier_mix(self) -> Mapping[ProductTier, int]: ...

    def apply_month_end(self, month_end: date) -> MonthEndResult: ...


class ProductView(Protocol):
    @property
    def reference(self) -> str: ...

    @property
    def amount(self) -> str: ...

    @property
    def rate(self) -> str: ...

    @property
    def tier(self) -> str: ...

    @property
    def term(self) -> str: ...

    @property
    def status(self) -> str: ...


@dataclass(frozen=True)
class Desk:
    """One product: its service, and its contracts as customers see them."""

    service: ProductService
    to_views: Callable[[Iterable[ProductContract], date], Sequence[ProductView]]

    def show(self, contracts: Iterable[ProductContract], today: date) -> list[str]:
        return [
            f"{v.reference} | {v.amount} | {v.rate} | {v.tier} | {v.term} | {v.status}"
            for v in self.to_views(contracts, today)
        ]


def desk_for(code: str, bank: Bank) -> Desk:
    desks = {
        "SAV7": Desk(bank.savings, savings_mapper.to_views),
        "CHE8": Desk(bank.checking, checking_mapper.to_views),
        "TER11": Desk(bank.term_deposit, term_deposit_mapper.to_views),
        "REW7": Desk(bank.rewards, rewards_mapper.to_views),
        "MOR8": Desk(bank.mortgage, mortgage_mapper.to_views),
        "PER12": Desk(bank.personal_loan, personal_loan_mapper.to_views),
        "CAR7": Desk(bank.car_loan, car_loan_mapper.to_views),
        "CRE10": Desk(bank.credit_card, credit_card_mapper.to_views),
        "PAY8": Desk(bank.payments, payments_mapper.to_views),
        "FRA5": Desk(bank.fraud, fraud_mapper.to_views),
        "FOR15": Desk(bank.foreign_exchange, foreign_exchange_mapper.to_views),
        "COM10": Desk(bank.compliance, compliance_mapper.to_views),
    }
    return desks[code]

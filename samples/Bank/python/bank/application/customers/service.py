"""Registers customers and keeps their risk rating."""

from dataclasses import dataclass, replace
from datetime import date
from decimal import Decimal
from uuid import UUID, uuid4

from bank.application.abstractions import AccountRepository, Clock, CustomerRepository
from bank.application.validation import Validator
from bank.domain.customers import Customer, RiskRating, Segment
from bank.domain.results import Error, Result

_SANCTIONED_COUNTRIES = frozenset({"XX", "ZZ"})


@dataclass(frozen=True)
class RegisterCustomer:
    name: str
    date_of_birth: date
    country: str
    segment: Segment
    monthly_income: Decimal


class RegisterCustomerValidator(Validator[RegisterCustomer]):
    def __init__(self) -> None:
        super().__init__()
        self._rule_for(lambda r: bool(r.name.strip()), "name.required", "A name is required.")
        self._rule_for(lambda r: len(r.name) <= 100, "name.length", "The name is too long.")
        self._rule_for(
            lambda r: len(r.country) == 2 and all(c.isupper() for c in r.country),
            "country.format",
            "Use a two-letter country code.",
        )
        self._rule_for(
            lambda r: r.country not in _SANCTIONED_COUNTRIES,
            "country.sanctioned",
            "The bank does not serve this country.",
        )
        self._rule_for(lambda r: r.monthly_income >= 0, "income.negative", "The income cannot be negative.")
        self._rule_for(lambda r: r.date_of_birth.year >= 1900, "dob.range", "The date of birth is not plausible.")


class CustomerService:
    def __init__(
        self,
        customers: CustomerRepository,
        accounts: AccountRepository,
        validator: RegisterCustomerValidator,
        clock: Clock,
    ) -> None:
        self._customers = customers
        self._accounts = accounts
        self._validator = validator
        self._clock = clock

    def register(self, request: RegisterCustomer) -> Result[Customer]:
        errors = self._validator.validate(request)
        if len(errors) > 0:
            return Result.fail(*errors)
        if request.date_of_birth > self._clock.today:
            return Result.fail(Error("dob.future", "The date of birth is in the future."))
        customer = Customer(
            uuid4(),
            request.name.strip(),
            request.date_of_birth,
            request.country,
            initial_risk(request),
            request.segment,
            request.monthly_income,
        )
        self._customers.add(customer)
        return Result.ok(customer)

    def review_risk(self, customer_id: UUID) -> Result[Customer]:
        customer = self._customers.get(customer_id)
        if customer is None:
            return Result.fail(Error.not_found("customer"))
        held = self._accounts.by_customer(customer_id)
        overdrawn = sum((-a.balance for a in held if a.balance < 0), Decimal(0))
        rating = customer.risk
        if overdrawn > customer.monthly_income * 3 and rating < RiskRating.HIGH:
            rating = RiskRating(rating + 1)
        elif overdrawn == 0 and len(held) >= 2 and rating == RiskRating.MEDIUM:
            rating = RiskRating.LOW
        updated = replace(customer, risk=rating)
        self._customers.update(updated)
        return Result.ok(updated)


def initial_risk(request: RegisterCustomer) -> RiskRating:
    points = 0
    if request.country not in ("NL", "BE", "DE", "LU"):
        points += 2
    if request.segment == Segment.BUSINESS:
        points += 1
    if request.monthly_income == 0:
        points += 1
    elif request.monthly_income > 50_000:
        points += 2
    match points:
        case 0:
            return RiskRating.LOW
        case 1 | 2:
            return RiskRating.MEDIUM
        case _:
            return RiskRating.HIGH

from datetime import date, timedelta
from decimal import Decimal
from uuid import UUID, uuid4

import pytest

from bank.application.abstractions import ProductContract
from bank.application.foreign_exchange import mapper
from bank.domain.customers import ProductTier
from bank.domain.dates import add_months

TODAY = date(2026, 6, 15)


def contract(term: int, start: date, amount: Decimal = Decimal("1234.5")) -> ProductContract:
    contract_id = UUID("0123456789abcdef0123456789abcdef")
    return ProductContract(
        contract_id, uuid4(), uuid4(), "FOR15", amount, term, Decimal("0.0425"), ProductTier.SILVER, start
    )


@pytest.mark.parametrize(("term", "expected"), [(0, "open-ended"), (30, "2 years 6 months")])
def test_term_is_written_out(term: int, expected: str) -> None:
    assert mapper.to_view(contract(term, TODAY), TODAY).term == expected


def test_view_shows_reference_amount_and_status() -> None:
    view = mapper.to_view(contract(12, add_months(TODAY, -13)), TODAY)
    assert view.reference == "FOR15-01234567"
    assert view.amount == "1,234.50"
    assert view.tier == "silver"
    assert view.status == "ended"
    assert mapper.to_view(contract(12, TODAY + timedelta(days=1)), TODAY).status == "pending"
    views = mapper.to_views([contract(0, TODAY), contract(0, TODAY, Decimal(2000))], TODAY)
    assert [v.amount for v in views] == ["2,000.00", "1,234.50"]

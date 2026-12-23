"""Whole-bank scenarios: every product opened for a customer, then month-end and reporting over all of them."""

from datetime import date
from decimal import Decimal

import pytest
from bank_fixture import BankFixture

from bank.application.month_end.processor import last_day_of
from bank.application.validation import ProductRequest
from bank.domain.customers import Customer, RiskRating


def customer_with_every_product(end_to_end: BankFixture) -> Customer:
    customer = end_to_end.new_customer(income=Decimal(6000))
    bank = end_to_end.bank
    assert bank.savings.open(ProductRequest(customer.id, Decimal(2000), 0, "EUR")).is_success
    assert bank.checking.open(ProductRequest(customer.id, Decimal(2000), 0, "EUR")).is_success
    assert bank.term_deposit.open(ProductRequest(customer.id, Decimal(2000), 12, "EUR")).is_success
    assert bank.rewards.open(ProductRequest(customer.id, Decimal(2000), 0, "EUR")).is_success
    assert bank.mortgage.open(ProductRequest(customer.id, Decimal(2000), 60, "EUR")).is_success
    assert bank.personal_loan.open(ProductRequest(customer.id, Decimal(2000), 36, "EUR")).is_success
    assert bank.car_loan.open(ProductRequest(customer.id, Decimal(2000), 36, "EUR")).is_success
    assert bank.credit_card.open(ProductRequest(customer.id, Decimal(2000), 36, "EUR")).is_success
    assert bank.payments.open(ProductRequest(customer.id, Decimal(500), 0, "EUR")).is_success
    assert bank.fraud.open(ProductRequest(customer.id, Decimal(500), 0, "EUR")).is_success
    assert bank.foreign_exchange.open(ProductRequest(customer.id, Decimal(500), 0, "EUR")).is_success
    assert bank.compliance.open(ProductRequest(customer.id, Decimal(500), 0, "EUR")).is_success
    return customer


def test_month_end_processes_every_product(end_to_end: BankFixture) -> None:
    customer_with_every_product(end_to_end)
    report = end_to_end.bank.month_end.run(last_day_of(2026, 6))
    assert len(report.products) == 12
    assert report.contracts >= 12
    assert report.total_credited > 0
    assert report.total_charged > 0
    assert report.largest is not None
    assert [p.product for p in report.products] == sorted(p.product for p in report.products)


def test_reporting_shows_exposure_per_product_and_risk(end_to_end: BankFixture) -> None:
    customer = customer_with_every_product(end_to_end)
    reporting = end_to_end.bank.reporting_service
    exposure = reporting.exposure()
    assert len(exposure) == 12
    assert all(line.amount > 0 and line.contracts > 0 for line in exposure)
    assert reporting.exposure_by_risk()[RiskRating.LOW] > 0
    top = reporting.top_customers(3)
    assert len(top) == 3
    assert top[0].amount >= top[1].amount
    assert customer.id in [t.customer_id for t in reporting.top_customers(1000)]


def test_month_end_is_refused_mid_month(end_to_end: BankFixture) -> None:
    with pytest.raises(ValueError, match="last day of a month"):
        end_to_end.bank.month_end.run(date(2026, 6, 15))


@pytest.mark.parametrize(("year", "month", "day"), [(2026, 2, 28), (2028, 2, 29), (2026, 12, 31)])
def test_last_day_of_a_month(year: int, month: int, day: int) -> None:
    assert last_day_of(year, month) == date(year, month, day)

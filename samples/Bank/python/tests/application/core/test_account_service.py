from decimal import Decimal
from uuid import uuid4

import pytest
from bank_fixture import BankFixture

from bank.domain.accounts import Account, AccountStatus
from bank.domain.customers import RiskRating, Segment


def open_account(seeded: BankFixture, deposit: Decimal = Decimal(0), overdraft: Decimal = Decimal(0)) -> Account:
    customer = seeded.new_customer()
    service = seeded.bank.account_service
    opened = service.open(customer.id, "CUR", "EUR", overdraft)
    assert opened.is_success
    if deposit > 0:
        assert service.deposit(opened.value.id, deposit, "salary").is_success
    return opened.value


def test_open_refuses_unknown_customers_and_currencies(seeded: BankFixture) -> None:
    customer = seeded.new_customer()
    service = seeded.bank.account_service
    assert service.open(uuid4(), "CUR", "EUR").has_error("customer.notFound")
    assert service.open(customer.id, "CUR", "XYZ").has_error("currency.unsupported")


def test_high_risk_customers_get_no_overdraft(seeded: BankFixture) -> None:
    customer = seeded.new_customer(country="PT", segment=Segment.BUSINESS, income=Decimal(0))
    assert customer.risk == RiskRating.HIGH
    opened = seeded.bank.account_service.open(customer.id, "CUR", "EUR", Decimal(500))
    assert opened.has_error("overdraft.notAllowed")


def test_a_customer_holds_at_most_ten_open_accounts(seeded: BankFixture) -> None:
    customer = seeded.new_customer()
    service = seeded.bank.account_service
    for _ in range(10):
        assert service.open(customer.id, "CUR", "EUR").is_success
    assert service.open(customer.id, "CUR", "EUR").has_error("account.tooMany")


def test_deposit_and_withdraw_move_the_balance(seeded: BankFixture) -> None:
    account = open_account(seeded, deposit=Decimal(1000))
    after = seeded.bank.account_service.withdraw(account.id, Decimal(250), "rent")
    assert after.value == 750
    assert account.balance == 750


@pytest.mark.parametrize("amount", [Decimal(0), Decimal(-5)])
def test_amounts_must_be_positive(seeded: BankFixture, amount: Decimal) -> None:
    account = open_account(seeded)
    service = seeded.bank.account_service
    assert service.deposit(account.id, amount, "x").has_error("amount.positive")
    assert service.withdraw(account.id, amount, "x").has_error("amount.positive")


def test_withdrawals_respect_the_daily_limit(seeded: BankFixture) -> None:
    account = open_account(seeded, deposit=Decimal(9000))
    service = seeded.bank.account_service
    assert service.withdraw(account.id, Decimal(3000), "a").is_success
    assert service.withdraw(account.id, Decimal(2000), "b").is_success
    assert service.withdraw(account.id, Decimal("0.01"), "c").has_error("limit.daily")


def test_withdrawals_cannot_exceed_balance_and_overdraft(seeded: BankFixture) -> None:
    account = open_account(seeded, deposit=Decimal(100), overdraft=Decimal(50))
    service = seeded.bank.account_service
    assert service.withdraw(account.id, Decimal("150.01"), "x").has_error("funds.insufficient")
    assert service.withdraw(account.id, Decimal(150), "x").value == -50


def test_frozen_accounts_take_no_bookings(seeded: BankFixture) -> None:
    account = open_account(seeded, deposit=Decimal(100))
    service = seeded.bank.account_service
    account.freeze()
    assert service.deposit(account.id, Decimal(1), "x").has_error("account.notOpen")
    assert service.withdraw(account.id, Decimal(1), "x").has_error("account.notOpen")
    account.unfreeze()
    assert service.deposit(account.id, Decimal(1), "x").is_success


def test_only_empty_accounts_close(seeded: BankFixture) -> None:
    account = open_account(seeded, deposit=Decimal(10))
    service = seeded.bank.account_service
    assert service.close(account.id).has_error("account.notEmpty")
    service.withdraw(account.id, Decimal(10), "x")
    assert service.close(account.id).is_success
    assert account.status == AccountStatus.CLOSED
    assert service.close(uuid4()).has_error("account.notFound")


def test_summaries_list_open_accounts_by_product_then_balance(seeded: BankFixture) -> None:
    customer = seeded.new_customer()
    service = seeded.bank.account_service
    a = service.open(customer.id, "SAV", "EUR").value
    b = service.open(customer.id, "CUR", "EUR").value
    c = service.open(customer.id, "CUR", "EUR").value
    service.deposit(c.id, Decimal(50), "x")
    service.close(a.id)
    assert [s.id for s in service.summaries(customer.id)] == [c.id, b.id]

from decimal import Decimal
from uuid import uuid4

import pytest
from bank_fixture import NOW, BankFixture

from bank.application.statements.service import render
from bank.domain.accounts import EntryKind, LedgerEntry


def test_a_statement_totals_the_month(seeded: BankFixture) -> None:
    customer = seeded.new_customer()
    accounts = seeded.bank.account_service
    account = accounts.open(customer.id, "CUR", "EUR").value
    accounts.deposit(account.id, Decimal(500), "salary")
    accounts.withdraw(account.id, Decimal(120), "groceries")
    accounts.deposit(account.id, Decimal(20), "refund")
    seeded.bank.ledger.post(
        LedgerEntry(uuid4(), account.id, Decimal(100), "EUR", EntryKind.DEPOSIT, NOW.replace(month=5), "earlier")
    )

    statement = seeded.bank.statement_service.build(account.id, 2026, 6).value
    assert statement.opening == 100
    assert statement.closing == 500
    assert statement.credits == 520
    assert statement.debits == 120
    assert len(statement.lines) == 3
    assert statement.by_kind[EntryKind.DEPOSIT] == 520
    text = render(statement)
    assert "Statement 2026-06" in text
    assert "Closing balance 500.00" in text


@pytest.mark.parametrize("month", [0, 13])
def test_the_month_must_exist(seeded: BankFixture, month: int) -> None:
    assert seeded.bank.statement_service.build(uuid4(), 2026, month).has_error("month.invalid")


def test_unknown_accounts_have_no_statement(seeded: BankFixture) -> None:
    assert seeded.bank.statement_service.build(uuid4(), 2026, 6).has_error("account.notFound")

from dataclasses import replace
from datetime import date, datetime, timezone
from decimal import Decimal
from uuid import uuid4

import pytest

from bank.domain.accounts import Account, AccountStatus, EntryKind, LedgerEntry
from bank.domain.errors import AccountNotOpenError, DomainError, InsufficientFundsError


def new_account(overdraft: Decimal = Decimal(0)) -> Account:
    return Account(uuid4(), uuid4(), "CUR", "EUR", date(2026, 1, 1), overdraft)


def test_credit_and_debit() -> None:
    account = new_account(overdraft=Decimal(100))
    account.credit(Decimal(50))
    account.debit(Decimal(120))
    assert account.balance == -70
    assert account.available == 30
    with pytest.raises(InsufficientFundsError) as caught:
        account.debit(Decimal("30.01"))
    assert caught.value.available == 30


@pytest.mark.parametrize("amount", [Decimal(0), Decimal(-1)])
def test_amounts_must_be_positive(amount: Decimal) -> None:
    account = new_account()
    with pytest.raises(DomainError) as caught:
        account.credit(amount)
    assert caught.type is DomainError
    with pytest.raises(DomainError) as caught:
        account.debit(amount)
    assert caught.type is DomainError


def test_frozen_and_closed_accounts() -> None:
    account = new_account()
    account.freeze()
    with pytest.raises(AccountNotOpenError):
        account.credit(Decimal(1))
    account.unfreeze()
    account.credit(Decimal(1))
    with pytest.raises(DomainError) as caught:
        account.close()
    assert caught.type is DomainError
    account.debit(Decimal(1))
    account.close()
    assert account.status == AccountStatus.CLOSED
    with pytest.raises(AccountNotOpenError):
        account.freeze()


def test_overdraft_changes() -> None:
    account = new_account(overdraft=Decimal(100))
    account.debit(Decimal(80))
    with pytest.raises(DomainError) as caught:
        account.change_overdraft(Decimal(50))
    assert caught.type is DomainError
    with pytest.raises(DomainError) as caught:
        account.change_overdraft(Decimal(-1))
    assert caught.type is DomainError
    account.change_overdraft(Decimal(80))
    assert account.available == 0


def test_ledger_entries_know_their_sign() -> None:
    epoch = datetime(1970, 1, 1, tzinfo=timezone.utc)
    credit = LedgerEntry(uuid4(), uuid4(), Decimal(5), "EUR", EntryKind.INTEREST, epoch, "i")
    debit = replace(credit, kind=EntryKind.FEE)
    assert credit.signed_amount == 5
    assert debit.signed_amount == -5

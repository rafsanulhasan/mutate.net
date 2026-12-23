"""Builds monthly statements from the ledger."""

from collections.abc import Mapping, Sequence
from dataclasses import dataclass
from datetime import date, timezone
from decimal import Decimal
from uuid import UUID

from bank.application.abstractions import AccountRepository, Ledger
from bank.domain.accounts import EntryKind, LedgerEntry
from bank.domain.dates import add_months
from bank.domain.formatting import grouped
from bank.domain.results import Error, Result


@dataclass(frozen=True)
class StatementLine:
    date: date
    description: str
    amount: Decimal
    balance: Decimal


@dataclass(frozen=True)
class Statement:
    account_id: UUID
    year: int
    month: int
    opening: Decimal
    closing: Decimal
    credits: Decimal
    debits: Decimal
    lines: Sequence[StatementLine]
    by_kind: Mapping[EntryKind, Decimal]


class StatementService:
    def __init__(self, accounts: AccountRepository, ledger: Ledger) -> None:
        self._accounts = accounts
        self._ledger = ledger

    def build(self, account_id: UUID, year: int, month: int) -> Result[Statement]:
        if month < 1 or month > 12:
            return Result.fail(Error("month.invalid", "The month must be 1 to 12."))
        account = self._accounts.get(account_id)
        if account is None:
            return Result.fail(Error.not_found("account"))
        entries = self._ledger.for_account(account_id)
        first = date(year, month, 1)
        following = add_months(first, 1)
        opening = sum((e.signed_amount for e in entries if _date_of(e) < first), Decimal(0))
        in_month = sorted(
            (e for e in entries if _date_of(e) >= first and _date_of(e) < following), key=lambda e: e.booked_at
        )
        lines: list[StatementLine] = []
        balance = opening
        for entry in in_month:
            balance += entry.signed_amount
            lines.append(StatementLine(_date_of(entry), entry.description, entry.signed_amount, balance))
        credits = sum((e.amount for e in in_month if e.is_credit), Decimal(0))
        debits = sum((e.amount for e in in_month if not e.is_credit), Decimal(0))
        by_kind: dict[EntryKind, Decimal] = {}
        for entry in in_month:
            by_kind[entry.kind] = by_kind.get(entry.kind, Decimal(0)) + entry.amount
        return Result.ok(Statement(account_id, year, month, opening, balance, credits, debits, lines, by_kind))


def render(statement: Statement) -> str:
    lines = [
        f"Statement {statement.year}-{statement.month:02d}",
        f"Opening balance {grouped(statement.opening)}",
    ]
    for line in statement.lines:
        lines.append(f"{line.date} {line.description:<30} {grouped(line.amount):>12} {grouped(line.balance):>12}")
    lines.append(f"Closing balance {grouped(statement.closing)}")
    return "\n".join(lines) + "\n"


def _date_of(entry: LedgerEntry) -> date:
    return entry.booked_at.astimezone(timezone.utc).date()

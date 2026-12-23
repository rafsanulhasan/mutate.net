from datetime import date
from decimal import Decimal
from uuid import UUID, uuid4

from bank_fixture import BankFixture

from bank.application.validation import ProductRequest
from bank.domain.customers import ProductTier


def request(customer_id: UUID, amount: Decimal = Decimal(2000)) -> ProductRequest:
    return ProductRequest(customer_id, amount, 36, "EUR")


def test_quote_for_an_eligible_customer_succeeds(seeded: BankFixture) -> None:
    customer = seeded.new_customer()
    quote = seeded.bank.personal_loan.quote(request(customer.id))
    assert quote.is_success, quote.errors
    assert quote.value.amount == 2000
    assert quote.value.tier == ProductTier.BRONZE
    assert not quote.value.manual_review
    assert quote.value.rate == Decimal("0.0690")
    assert Decimal("61.64") <= quote.value.monthly_amount <= Decimal("61.68")


def test_quote_for_an_unknown_customer_fails(seeded: BankFixture) -> None:
    assert seeded.bank.personal_loan.quote(request(uuid4())).has_error("customer.notFound")


def test_quote_for_a_customer_outside_the_markets_is_refused(seeded: BankFixture) -> None:
    customer = seeded.new_customer(country="PT")
    assert seeded.bank.personal_loan.quote(request(customer.id)).has_error("customer.notEligible")


def test_an_invalid_request_is_refused(seeded: BankFixture) -> None:
    quote = seeded.bank.personal_loan.quote(request(uuid4(), Decimal(0)))
    assert quote.has_error("amount.positive")
    assert not quote.has_error("customer.notFound")


def test_open_books_the_contract_and_notifies(seeded: BankFixture) -> None:
    customer = seeded.new_customer()
    opened = seeded.bank.personal_loan.open(request(customer.id))
    assert opened.is_success, opened.errors
    contract = opened.value
    assert contract.product == "PER12"
    assert contract.starts_on == date(2026, 6, 15)
    account = seeded.bank.accounts.get(contract.account_id)
    assert account is not None
    assert account.balance == -2000
    assert any(n.customer_id == customer.id and n.template == "PER12.opened" for n in seeded.bank.notifications.sent)
    (store,) = (s for s in seeded.bank.stores if s.product == "PER12")
    assert len(store.by_customer(customer.id)) == 1


def test_month_end_books_interest_and_fees_for_open_contracts(slow: BankFixture) -> None:
    customer = slow.new_customer()
    opened = slow.bank.personal_loan.open(ProductRequest(customer.id, Decimal(2000), 36, "EUR"))
    assert opened.is_success, opened.errors
    result = slow.bank.personal_loan.apply_month_end(date(2026, 6, 30))
    assert result.contracts == 1
    assert Decimal("61.64") <= result.credited <= Decimal("61.68")
    assert result.charged > 0

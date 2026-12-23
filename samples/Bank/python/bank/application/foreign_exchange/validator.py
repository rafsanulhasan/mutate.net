"""What a ForeignExchange request must look like."""

from decimal import Decimal

from bank.application.validation import NIL_ID, ProductRequest, Validator
from bank.domain import currencies

MAX_AMOUNT = Decimal(1_000_000)
MIN_TERM = 0
MAX_TERM = 0


class ForeignExchangeValidator(Validator[ProductRequest]):
    def __init__(self) -> None:
        super().__init__()
        self._rule_for(lambda r: r.customer_id != NIL_ID, "customer.required", "A customer is required.")
        self._rule_for(lambda r: r.amount > 0, "amount.positive", "The amount must be positive.")
        self._rule_for(lambda r: r.amount <= MAX_AMOUNT, "amount.max", f"The amount may not exceed {MAX_AMOUNT}.")
        self._rule_for(
            lambda r: r.term_months >= MIN_TERM and r.term_months <= MAX_TERM,
            "term.range",
            f"The term must be {MIN_TERM} to {MAX_TERM} months.",
        )
        self._rule_for(
            lambda r: currencies.is_supported(r.currency), "currency.unsupported", "The currency is not supported."
        )
        self._rule_for(
            lambda r: r.purpose is None or len(r.purpose) <= 200, "purpose.length", "The purpose is too long."
        )

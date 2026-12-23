from datetime import timedelta

import pytest
from bank_fixture import BankFixture


@pytest.fixture(scope="session")
def seeded() -> BankFixture:
    """A bank with a small book of customers and products, shared by the tests."""
    fixture = BankFixture()
    fixture.seed()
    return fixture


@pytest.fixture(scope="module")
def slow() -> BankFixture:
    """An empty bank with a database-like delay on every repository call: integration tests of 50 to 200 ms."""
    return BankFixture(latency=timedelta(milliseconds=12))


@pytest.fixture
def empty() -> BankFixture:
    """A bank with nothing in it."""
    return BankFixture()


@pytest.fixture(scope="module")
def end_to_end() -> BankFixture:
    """For end-to-end tests that open every product: a short delay, as against a local database."""
    fixture = BankFixture(latency=timedelta(milliseconds=2))
    fixture.seed()
    return fixture

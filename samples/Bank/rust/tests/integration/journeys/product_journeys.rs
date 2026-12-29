//! Every product from the first request to month end, through validator, policy, calculator, service, mapper, ledger
//! and notifications together. The unit tests check each part on its own and leave mutants alive that only show when
//! the parts meet: a message nobody reads, a limit that is off by one, a fee that never reaches the ledger.

use std::collections::BTreeMap;

use bank::application::{ProductContract, ProductRequest};
use bank::domain::{Customer, Error, Errors, LedgerEntry, ProductTier, RiskRating, Segment, text};
use chrono::{Days, NaiveDate};
use rust_decimal::{Decimal, dec};
use uuid::Uuid;

use super::product::{PRODUCT_CODES, product};
use crate::fixture::{BankFixture, CustomerSpec};

const JUNE: NaiveDate = NaiveDate::from_ymd_opt(2026, 6, 30).unwrap();
const JULY_2028: NaiveDate = NaiveDate::from_ymd_opt(2028, 7, 31).unwrap();

fn term(code: &str) -> i32 {
    match code {
        "TER11" | "PER12" | "CAR7" | "CRE10" => 36,
        "MOR8" => 66,
        _ => 0,
    }
}

fn wealthy() -> CustomerSpec {
    CustomerSpec {
        income: dec!(9000),
        ..CustomerSpec::default()
    }
}

#[track_caller]
fn open(
    fixture: &BankFixture,
    code: &str,
    customer: &Customer,
    amount: Decimal,
) -> ProductContract {
    let request = ProductRequest::new(customer.id, amount, term(code), "EUR");
    let opened = product(&fixture.bank, code).open(&request);
    opened.unwrap_or_else(|errors| panic!("{code}: {errors}"))
}

fn errors<const N: usize>(errors: [(&str, &str); N]) -> Errors {
    let errors = errors.map(|(code, message)| Error::new(code, message));
    Errors::from(errors.to_vec())
}

fn entries(fixture: &BankFixture, contract: &ProductContract) -> Vec<LedgerEntry> {
    fixture.bank.ledger.for_account(contract.account_id)
}

/// The bookings of a contract as text, in alphabetical order.
fn statement(fixture: &BankFixture, contract: &ProductContract) -> Vec<String> {
    let mut lines: Vec<String> = entries(fixture, contract)
        .iter()
        .map(|entry| {
            format!(
                "{} {}",
                entry.description,
                text::fixed(entry.signed_amount(), 2)
            )
        })
        .collect();
    lines.sort();
    lines
}

#[test]
fn a_request_over_the_limits_is_told_every_reason() {
    let fixture = BankFixture::empty();
    for (code, max_amount, min_term, max_term) in [
        ("SAV7", 1_000_000, 0, 0),
        ("CHE8", 250_000, 0, 0),
        ("TER11", 2_000_000, 3, 120),
        ("REW7", 100_000, 0, 0),
        ("MOR8", 1_500_000, 60, 360),
        ("PER12", 75_000, 6, 96),
        ("CAR7", 120_000, 12, 84),
        ("CRE10", 25_000, 1, 36),
        ("PAY8", 500_000, 0, 0),
        ("FRA5", 10_000_000, 0, 0),
        ("FOR15", 1_000_000, 0, 0),
        ("COM10", 10_000_000, 0, 0),
    ] {
        let desk = product(&fixture.bank, code);
        let limit = Decimal::from(max_amount);
        let term_range = format!("The term must be {min_term} to {max_term} months.");

        let over = desk.open(&ProductRequest {
            purpose: Some("x".repeat(201)),
            ..ProductRequest::new(Uuid::nil(), limit + dec!(0.01), max_term + 1, "XYZ")
        });
        let expected = errors([
            ("customer.required", "A customer is required."),
            (
                "amount.max",
                &format!("The amount may not exceed {max_amount}."),
            ),
            ("term.range", &term_range),
            ("currency.unsupported", "The currency is not supported."),
            ("purpose.length", "The purpose is too long."),
        ]);
        assert_eq!(Err(expected), over, "{code}");

        let request = ProductRequest::new(Uuid::new_v4(), Decimal::ZERO, min_term - 1, "EUR");
        let expected = errors([
            ("amount.positive", "The amount must be positive."),
            ("term.range", &term_range),
        ]);
        assert_eq!(Err(expected), desk.open(&request), "{code}");

        // The limits themselves are allowed; what is wrong here is only the customer.
        for term in [min_term, max_term] {
            let at_limit = desk.open(&ProductRequest {
                purpose: Some("x".repeat(200)),
                ..ProductRequest::new(Uuid::new_v4(), limit, term, "EUR")
            });
            let expected = errors([("customer.notFound", "customer was not found.")]);
            assert_eq!(Err(expected), at_limit, "{code} over {term} months");
        }
    }
}

#[test]
fn customers_the_product_is_not_for_are_told_why() {
    for code in PRODUCT_CODES {
        let fixture = BankFixture::empty();
        let desk = product(&fixture.bank, code);
        let abroad = fixture.new_customer(CustomerSpec {
            country: "PT",
            ..CustomerSpec::default()
        });
        let request = ProductRequest::new(abroad.id, dec!(1000), term(code), "EUR");
        let expected = errors([(
            "customer.notEligible",
            "The customer may not hold this product.",
        )]);
        assert_eq!(Err(expected), desk.open(&request), "{code}");

        let high_risk = fixture.new_customer(CustomerSpec {
            segment: Segment::Business,
            income: dec!(60_000),
            ..CustomerSpec::default()
        });
        assert_eq!(RiskRating::High, high_risk.risk);
        let request = ProductRequest {
            customer_id: high_risk.id,
            ..request
        };
        let expected = errors([("review.required", "The request needs a manual review.")]);
        assert_eq!(Err(expected), desk.open(&request), "{code}");
        assert_eq!(Decimal::ZERO, desk.portfolio(), "{code}");
    }
}

#[test]
fn a_contract_is_shown_and_announced() {
    for (code, rate, term) in [
        ("SAV7", "2.03 %", "open-ended"),
        ("CHE8", "0.28 %", "open-ended"),
        ("TER11", "3.13 %", "3 years"),
        ("REW7", "0.98 %", "open-ended"),
        ("MOR8", "3.40 %", "5 years 6 months"),
        ("PER12", "6.40 %", "3 years"),
        ("CAR7", "5.00 %", "3 years"),
        ("CRE10", "14.90 %", "3 years"),
    ] {
        let fixture = BankFixture::empty();
        let customer = fixture.new_customer(wealthy());
        let contract = open(&fixture, code, &customer, dec!(10_000));
        let id = contract.id.to_string()[..8].to_uppercase();
        let shown =
            product(&fixture.bank, code).show(std::slice::from_ref(&contract), contract.starts_on);
        let expected = format!("{code}-{id} | 10,000.00 | {rate} | silver | {term} | active");
        assert_eq!([expected], *shown);

        let sent = fixture.bank.notifications.sent();
        assert_eq!(1, sent.len(), "{code}");
        let values = [("amount", "10000.00"), ("rate", rate), ("tier", "Silver")];
        let values = BTreeMap::from(values.map(|(name, value)| (name, value.to_string())));
        assert_eq!(values, sent[0].values, "{code}");
    }
}

#[test]
fn the_portfolio_adds_up_contracts_and_tiers() {
    for code in PRODUCT_CODES {
        let fixture = BankFixture::empty();
        let desk = product(&fixture.bank, code);
        let retail = fixture.new_customer(wealthy());
        let premier = fixture.new_customer(CustomerSpec {
            segment: Segment::Premier,
            ..wealthy()
        });
        let small = open(&fixture, code, &retail, dec!(600));
        let other = open(&fixture, code, &retail, dec!(700));
        let silver = open(&fixture, code, &premier, dec!(800));
        assert_eq!(dec!(2100), desk.portfolio(), "{code}");
        let mix = BTreeMap::from([(ProductTier::Bronze, 2), (ProductTier::Silver, 1)]);
        assert_eq!(mix, desk.tier_mix(), "{code}");

        let today = small.starts_on;
        let shown = desk.show(&[small.clone(), silver, other], today);
        let amounts: Vec<&str> = shown
            .iter()
            .filter_map(|view| view.split(" | ").nth(1))
            .collect();
        assert_eq!(["800.00", "700.00", "600.00"], *amounts, "{code}");
        let yesterday = desk.show(&[small], today - Days::new(1));
        assert!(yesterday[0].ends_with("pending"), "{yesterday:?}");
    }
}

#[test]
fn month_end_passes_over_frozen_accounts() {
    for code in PRODUCT_CODES {
        let fixture = BankFixture::empty();
        let customer = fixture.new_customer(wealthy());
        let mut frozen = open(&fixture, code, &customer, dec!(1000));
        let active = open(&fixture, code, &customer, dec!(1000));

        // Month end goes by start date: the frozen account has to come first to show that the next one still has its turn.
        frozen.starts_on = frozen.starts_on.pred_opt().unwrap();
        let mut stores = fixture.bank.contracts.iter();
        let store = stores.find(|store| store.product() == code).unwrap();
        store.add(frozen.clone());
        let accounts = &fixture.bank.accounts;
        accounts.get(frozen.account_id).unwrap().freeze().unwrap();
        let before = entries(&fixture, &frozen).len();

        let result = product(&fixture.bank, code).month_end(JUNE).unwrap();

        assert_eq!((code, 1), (result.product.as_str(), result.contracts));
        assert_eq!(before, entries(&fixture, &frozen).len(), "{code}");
        let balance = accounts.get(active.account_id).unwrap().balance();
        let booked: Decimal = entries(&fixture, &active)
            .iter()
            .map(LedgerEntry::signed_amount)
            .sum();
        assert_eq!(balance, booked, "{code}");
    }
}

#[test]
fn the_ledger_tells_the_whole_story() {
    for (code, bookings, totals) in [
        (
            "SAV7",
            "Cash -400.00, Monthly fee -4.00, Monthly fee -4.00, Monthly interest 0.75, Monthly interest 0.87, Opening deposit 1000.00",
            "0.75/4.00, 0.87/4.00",
        ),
        (
            "CHE8",
            "Cash -400.00, Monthly interest 0.05, Monthly interest 0.18, Opening deposit 1000.00",
            "0.05/0.00, 0.18/0.00",
        ),
        (
            "TER11",
            "Cash -400.00, Monthly fee -5.00, Monthly fee -5.00, Monthly interest 1.25, Monthly interest 1.37, Opening deposit 1000.00",
            "1.25/5.00, 1.37/5.00",
        ),
        (
            "REW7",
            "Cash -400.00, Monthly interest 0.25, Monthly interest 0.38, Opening deposit 1000.00",
            "0.25/0.00, 0.38/0.00",
        ),
        (
            "MOR8",
            "Instalment received 16.86, Instalment received 16.86, Loan disbursement -1000.00, Loan interest -3.21, Loan interest -3.25",
            "16.86/3.25, 16.86/3.21",
        ),
        (
            "PER12",
            "Instalment received 30.83, Instalment received 30.83, Loan disbursement -1000.00, Loan interest -5.61, Loan interest -5.75",
            "30.83/5.75, 30.83/5.61",
        ),
        (
            "CAR7",
            "Instalment received 30.20, Instalment received 30.20, Loan disbursement -1000.00, Loan interest -4.47, Loan interest -4.58",
            "30.20/4.58, 30.20/4.47",
        ),
        (
            "CRE10",
            "Instalment received 34.86, Instalment received 34.86, Loan disbursement -1000.00, Loan interest -12.55, Loan interest -12.83",
            "34.86/12.83, 34.86/12.55",
        ),
        (
            "PAY8",
            "Cash -400.00, Funding 1000.00, Monthly service charge -0.60, Monthly service charge -0.60, Set-up charge -1.50",
            "0.00/0.60, 0.00/0.60",
        ),
        (
            "FRA5",
            "Cash -400.00, Funding 1000.00",
            "0.00/0.00, 0.00/0.00",
        ),
        (
            "FOR15",
            "Cash -400.00, Funding 1000.00, Monthly service charge -1.60, Monthly service charge -1.60, Set-up charge -4.00",
            "0.00/1.60, 0.00/1.60",
        ),
        (
            "COM10",
            "Cash -400.00, Funding 1000.00, Monthly service charge -0.40, Monthly service charge -0.40, Set-up charge -1.00",
            "0.00/0.40, 0.00/0.40",
        ),
    ] {
        let fixture = BankFixture::empty();
        let customer = fixture.new_customer(wealthy());
        let contract = open(&fixture, code, &customer, dec!(1000));
        // A loan is paid out in full, so there is nothing to withdraw and its ledger shows no cash.
        let accounts = &fixture.bank.account_service;
        let withdrawal = accounts.withdraw(contract.account_id, dec!(400), "Cash");
        assert_eq!(bookings.contains("Cash"), withdrawal.is_ok(), "{code}");
        let [first, later] = [JUNE, JULY_2028].map(|month_end| {
            let result = product(&fixture.bank, code).month_end(month_end).unwrap();
            [result.credited, result.charged]
                .map(|amount| text::fixed(amount, 2))
                .join("/")
        });
        assert_eq!(
            bookings,
            statement(&fixture, &contract).join(", "),
            "{code}"
        );
        assert_eq!(totals, format!("{first}, {later}"), "{code}");
    }
}

use bank::application::ProductContract;
use bank::application::foreign_exchange::mapper::{to_view, to_views};
use bank::domain::ProductTier;
use bank::domain::dates::add_months;
use chrono::{Days, NaiveDate};
use rust_decimal::{Decimal, dec};
use uuid::{Uuid, uuid};

use crate::fixture::TODAY;

fn contract(term_months: i32, starts_on: NaiveDate, amount: Decimal) -> ProductContract {
    ProductContract {
        id: uuid!("01234567-89ab-cdef-0123-456789abcdef"),
        customer_id: Uuid::new_v4(),
        account_id: Uuid::new_v4(),
        product: "FOR15".to_string(),
        amount,
        term_months,
        rate: dec!(0.0425),
        tier: ProductTier::Silver,
        starts_on,
    }
}

#[test]
fn term_is_written_out() {
    for (term, expected) in [(0, "open-ended"), (30, "2 years 6 months")] {
        let view = to_view(&contract(term, TODAY, dec!(1234.5)), TODAY);
        assert_eq!(expected, view.term);
    }
}

#[test]
fn view_shows_reference_amount_and_status() {
    let view = to_view(&contract(12, add_months(TODAY, -13), dec!(1234.5)), TODAY);
    assert_eq!("FOR15-01234567", view.reference);
    assert_eq!("1,234.50", view.amount);
    assert_eq!("silver", view.tier);
    assert_eq!("ended", view.status);
    let tomorrow = TODAY + Days::new(1);
    let pending = to_view(&contract(12, tomorrow, dec!(1234.5)), TODAY);
    assert_eq!("pending", pending.status);
    let contracts = [
        contract(0, TODAY, dec!(1234.5)),
        contract(0, TODAY, dec!(2000)),
    ];
    let amounts: Vec<String> = to_views(&contracts, TODAY)
        .into_iter()
        .map(|view| view.amount)
        .collect();
    assert_eq!(["2,000.00", "1,234.50"], *amounts);
}

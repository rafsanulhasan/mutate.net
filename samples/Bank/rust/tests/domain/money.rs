use bank::domain::{DomainError, Money, currencies};
use rust_decimal::{Decimal, dec};

fn euro(amount: Decimal) -> Money {
    Money::new(amount, "EUR")
}

#[test]
fn adding() {
    for (a, b, sum) in [
        (dec!(10.25), dec!(4.75), dec!(15.00)),
        (dec!(-3), dec!(3), dec!(0)),
        (dec!(0.1), dec!(0.2), dec!(0.3)),
    ] {
        assert_eq!(Ok(euro(sum)), euro(a).plus(&euro(b)));
    }
}

#[test]
fn currencies_do_not_mix() {
    let dollar = Money::new(dec!(1), "USD");
    let mismatch = DomainError::CurrencyMismatch {
        left: "EUR".to_string(),
        right: "USD".to_string(),
    };
    assert_eq!(Err(mismatch.clone()), euro(dec!(1)).plus(&dollar));
    assert_eq!(Err(mismatch), euro(dec!(1)).is_more_than(&dollar));
}

#[test]
fn comparisons() {
    let one = euro(dec!(1));
    let two = euro(dec!(2));
    assert_eq!(Ok(true), two.is_more_than(&one));
    assert_eq!(Ok(true), one.is_less_than(&two));
    assert_eq!(Ok(true), one.is_at_most(&euro(dec!(1))));
    assert_eq!(Ok(true), two.is_at_least(&one));
    assert_eq!(Ok(false), one.is_at_least(&two));
    let difference = one.minus(&two).unwrap();
    assert_eq!(euro(dec!(-1)), difference);
    assert!(difference.is_negative());
    assert_eq!(one, difference.abs());
}

#[test]
fn rounding_follows_the_currency() {
    for (amount, currency, expected) in [
        (dec!(2.345), "EUR", dec!(2.34)),
        (dec!(2.355), "EUR", dec!(2.36)),
        (dec!(123.5), "JPY", dec!(124)),
    ] {
        assert_eq!(expected, Money::new(amount, currency).round().amount);
    }
}

#[test]
fn text() {
    assert_eq!("1,234.50 EUR", euro(dec!(1234.5)).to_string());
}

#[test]
fn currency_table() {
    assert!(currencies::is_supported("CHF"));
    assert!(!currencies::is_supported("XYZ"));
    assert_eq!(0, currencies::decimal_places("JPY"));
    assert_eq!(2, currencies::decimal_places("XYZ"));
    assert_eq!(6, currencies::all().count());
}

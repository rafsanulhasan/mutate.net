//! Calendar arithmetic; a day the target month does not have becomes its last day.

use chrono::{Months, NaiveDate};

pub fn add_months(date: NaiveDate, months: i32) -> NaiveDate {
    let count = Months::new(months.unsigned_abs());
    if months < 0 {
        date - count
    } else {
        date + count
    }
}

pub fn add_years(date: NaiveDate, years: i32) -> NaiveDate {
    add_months(date, years * 12)
}

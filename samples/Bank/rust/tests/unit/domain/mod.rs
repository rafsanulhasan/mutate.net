use chrono::NaiveDate;

mod accounts;
mod customers;
mod money;
mod policies;

fn date(year: i32, month: u32, day: u32) -> NaiveDate {
    NaiveDate::from_ymd_opt(year, month, day).unwrap()
}

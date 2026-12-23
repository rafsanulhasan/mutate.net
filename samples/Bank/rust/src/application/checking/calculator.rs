//! Interest and fees of the checking product.

use rust_decimal::{Decimal, dec};

pub const BASE_RATE: Decimal = dec!(0.0010);
pub const RATE_CAP: Decimal = dec!(0.0050);
pub const MONTHLY_FEE: Decimal = dec!(7.50);
pub const MINIMUM_BALANCE: Decimal = dec!(500);
pub const FREE_TRANSACTIONS: i32 = 20;
pub const PER_TRANSACTION_FEE: Decimal = dec!(0.10);
pub const FEE_CAP: Decimal = dec!(25.00);

pub fn annual_rate(balance: Decimal, tenure_months: i32) -> Decimal {
    let mut rate = BASE_RATE;
    if balance >= dec!(25_000) {
        rate += dec!(0.0015);
    } else if balance >= dec!(2500) {
        rate += dec!(0.0005);
    }

    if tenure_months > 24 {
        rate += dec!(0.0025);
    }

    rate.min(RATE_CAP)
}

pub fn monthly_interest(balance: Decimal, tenure_months: i32) -> Decimal {
    if balance <= Decimal::ZERO {
        return Decimal::ZERO;
    }

    (balance * annual_rate(balance, tenure_months) / dec!(12)).round_dp(2)
}

pub fn fee(balance: Decimal, transactions: i32) -> Decimal {
    let mut fee = if balance < MINIMUM_BALANCE {
        MONTHLY_FEE
    } else {
        Decimal::ZERO
    };
    let extra = (transactions - FREE_TRANSACTIONS).max(0);
    fee += Decimal::from(extra) * PER_TRANSACTION_FEE;
    fee.min(FEE_CAP)
}

/// The balance after some months of interest less fees.
pub fn project(balance: Decimal, months: i32, tenure_months: i32) -> Decimal {
    let mut projected = balance;
    for month in 0..months {
        projected += monthly_interest(projected, tenure_months + month) - fee(projected, 0);
    }

    projected.round_dp(2)
}

pub fn interest_schedule(balance: Decimal, months: i32, tenure_months: i32) -> Vec<Decimal> {
    (0..months)
        .map(|month| monthly_interest(balance, tenure_months + month))
        .collect()
}

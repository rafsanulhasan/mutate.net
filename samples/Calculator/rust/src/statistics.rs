//! Figures over a list of values.

use crate::{CalculatorError, Result};

pub fn sum(values: &[f64]) -> f64 {
    let mut total = 0.0;
    for value in values {
        total += value;
    }

    total
}

pub fn mean(values: &[f64]) -> Result<f64> {
    require_values(values)?;
    Ok(sum(values) / values.len() as f64)
}

pub fn median(values: &[f64]) -> Result<f64> {
    require_values(values)?;
    let mut sorted = values.to_vec();
    sorted.sort_by(f64::total_cmp);
    let middle = sorted.len() / 2;
    if sorted.len() % 2 == 1 {
        Ok(sorted[middle])
    } else {
        Ok((sorted[middle - 1] + sorted[middle]) / 2.0)
    }
}

/// The variance of a whole population.
pub fn variance(values: &[f64]) -> Result<f64> {
    let mean = mean(values)?;
    let mut total = 0.0;
    for value in values {
        total += (value - mean) * (value - mean);
    }

    Ok(total / values.len() as f64)
}

pub fn standard_deviation(values: &[f64]) -> Result<f64> {
    Ok(variance(values)?.sqrt())
}

pub fn smallest(values: &[f64]) -> Result<f64> {
    require_values(values)?;
    let mut smallest = values[0];
    for &value in values {
        if value < smallest {
            smallest = value;
        }
    }

    Ok(smallest)
}

pub fn largest(values: &[f64]) -> Result<f64> {
    require_values(values)?;
    let mut largest = values[0];
    for &value in values {
        if value > largest {
            largest = value;
        }
    }

    Ok(largest)
}

fn require_values(values: &[f64]) -> Result<()> {
    if values.is_empty() {
        return Err(CalculatorError::new("at least one value is needed"));
    }

    Ok(())
}

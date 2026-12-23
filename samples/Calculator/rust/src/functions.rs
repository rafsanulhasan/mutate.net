//! The functions an expression can call, by name.

use std::f64::consts;

use crate::{CalculatorError, Result, arithmetic, statistics};

pub fn call(name: &str, arguments: &[f64]) -> Result<f64> {
    match name {
        "sqrt" => arithmetic::square_root(single(name, arguments)?),
        "abs" => Ok(single(name, arguments)?.abs()),
        "sin" => Ok(single(name, arguments)?.sin()),
        "cos" => Ok(single(name, arguments)?.cos()),
        "tan" => Ok(single(name, arguments)?.tan()),
        "ln" => arithmetic::logarithm(single(name, arguments)?, consts::E),
        "log" => {
            require_count(name, arguments, 1, 2)?;
            let base = if arguments.len() == 2 {
                arguments[1]
            } else {
                10.0
            };
            arithmetic::logarithm(arguments[0], base)
        }
        "round" => {
            require_count(name, arguments, 1, 2)?;
            let digits = if arguments.len() == 2 {
                arguments[1] as i32
            } else {
                0
            };
            arithmetic::round(arguments[0], digits)
        }
        "gcd" => {
            require_count(name, arguments, 2, 2)?;
            let divisor =
                arithmetic::greatest_common_divisor(arguments[0] as i64, arguments[1] as i64);
            Ok(divisor as f64)
        }
        "lcm" => {
            require_count(name, arguments, 2, 2)?;
            let multiple =
                arithmetic::least_common_multiple(arguments[0] as i64, arguments[1] as i64);
            Ok(multiple as f64)
        }
        "sum" => Ok(statistics::sum(arguments)),
        "mean" => statistics::mean(arguments),
        "median" => statistics::median(arguments),
        "stdev" => statistics::standard_deviation(arguments),
        "min" => statistics::smallest(arguments),
        "max" => statistics::largest(arguments),
        _ => Err(CalculatorError::new(format!("unknown function '{name}'"))),
    }
}

fn single(name: &str, arguments: &[f64]) -> Result<f64> {
    require_count(name, arguments, 1, 1)?;
    Ok(arguments[0])
}

fn require_count(name: &str, arguments: &[f64], least: usize, most: usize) -> Result<()> {
    if arguments.len() < least || arguments.len() > most {
        return Err(CalculatorError::new(format!(
            "wrong number of arguments for '{name}'"
        )));
    }

    Ok(())
}

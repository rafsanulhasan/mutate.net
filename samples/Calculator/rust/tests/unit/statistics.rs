use calculator::statistics::*;

#[test]
fn sums_and_averages() {
    assert_eq!(10.0, sum(&[1.0, 2.0, 3.0, 4.0]));
    assert_eq!(0.0, sum(&[]));
    assert_eq!(Ok(2.5), mean(&[1.0, 2.0, 3.0, 4.0]));
}

#[test]
fn the_median_is_the_middle_or_the_mean_of_the_two_middle_values() {
    assert_eq!(Ok(3.0), median(&[5.0, 3.0, 1.0]));
    assert_eq!(Ok(4.0), median(&[9.0, 1.0, 3.0, 5.0]));
}

#[test]
fn measures_spread() {
    let values = [2.0, 4.0, 4.0, 4.0, 5.0, 5.0, 7.0, 9.0];
    assert_eq!(Ok(4.0), variance(&values));
    assert_eq!(Ok(2.0), standard_deviation(&values));
}

#[test]
fn finds_the_ends() {
    assert_eq!(Ok(-1.0), smallest(&[2.0, -1.0, 4.0]));
    assert_eq!(Ok(4.0), largest(&[2.0, 4.0, -1.0]));
}

#[test]
fn needs_values() {
    assert!(mean(&[]).is_err());
    assert!(median(&[]).is_err());
    assert!(variance(&[]).is_err());
    assert!(smallest(&[]).is_err());
    assert!(largest(&[]).is_err());
}

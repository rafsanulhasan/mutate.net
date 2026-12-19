use rust_calculator::{apply, largest, sum};

#[test]
fn sums() {
    assert_eq!(sum(&[1, 2, 3]), 6);
}

#[test]
fn finds_the_largest() {
    assert_eq!(largest(&[3, 9, 2]), Some(9));
}

#[test]
fn applies_operators() {
    assert_eq!(apply('+', 2, 3), Some(5));
    assert_eq!(apply('?', 2, 3), None);
}

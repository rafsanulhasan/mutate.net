import { describe, expect, it } from 'vitest';
import * as arithmetic from '../../src/arithmetic.js';
import { CalculatorError } from '../../src/calculator-error.js';

describe('arithmetic', () => {
  it('divides', () => {
    expect(arithmetic.divide(5, 2)).toBe(2.5);
    expect(() => arithmetic.divide(5, 0)).toThrow(new CalculatorError('cannot divide by zero'));
  });

  it('gives the remainder the sign of the divisor', () => {
    expect(arithmetic.modulo(7, 3)).toBe(1);
    expect(arithmetic.modulo(7, -3)).toBe(-2);
    expect(() => arithmetic.modulo(7, 0)).toThrow(CalculatorError);
  });

  it('raises to a power', () => {
    expect(arithmetic.power(2, 10)).toBe(1024);
    expect(arithmetic.power(0, 2)).toBe(0);
    expect(arithmetic.power(0, 0)).toBe(1);
    expect(() => arithmetic.power(0, -1)).toThrow(new CalculatorError('cannot divide by zero'));
    expect(() => arithmetic.power(-8, 0.5)).toThrow(new CalculatorError('the power is not a real number'));
  });

  it('takes roots', () => {
    expect(arithmetic.squareRoot(9)).toBe(3);
    expect(arithmetic.squareRoot(0)).toBe(0);
    expect(() => arithmetic.squareRoot(-1)).toThrow(CalculatorError);
  });

  it('takes logarithms', () => {
    expect(arithmetic.logarithm(32, 2)).toBeCloseTo(5, 12);
    expect(arithmetic.logarithm(2, 0.5)).toBeCloseTo(-1, 12);
  });

  it.each([
    [0, 10],
    [-1, 10],
    [5, 0],
    [5, -2],
    [5, 1],
  ])('has no logarithm of %d in base %d', (value, numberBase) => {
    expect(() => arithmetic.logarithm(value, numberBase)).toThrow(CalculatorError);
  });

  it.each([
    [0, 1],
    [1, 1],
    [5, 120],
    [10, 3628800],
  ])('takes the factorial of %d', (value, expected) => {
    expect(arithmetic.factorial(value)).toBe(expected);
  });

  it('needs a whole number in range for a factorial', () => {
    expect(arithmetic.factorial(170)).toBeLessThan(Infinity);
    expect(() => arithmetic.factorial(171)).toThrow(CalculatorError);
    expect(() => arithmetic.factorial(-1)).toThrow(CalculatorError);
    expect(() => arithmetic.factorial(2.5)).toThrow(CalculatorError);
  });

  it.each([
    [12, 18, 6],
    [-12, 18, 6],
    [17, 5, 1],
    [0, 4, 4],
    [4, 0, 4],
  ])('finds the greatest common divisor of %d and %d', (left, right, expected) => {
    expect(arithmetic.greatestCommonDivisor(left, right)).toBe(expected);
  });

  it.each([
    [4, 6, 12],
    [-4, 6, 12],
    [0, 6, 0],
    [6, 0, 0],
  ])('finds the least common multiple of %d and %d', (left, right, expected) => {
    expect(arithmetic.leastCommonMultiple(left, right)).toBe(expected);
  });

  it.each([
    [2.5, 0, 3],
    [-2.5, 0, -3],
    [2.4, 0, 2],
    [1.25, 1, 1.3],
    [1234.5678, 2, 1234.57],
    [0, 3, 0],
  ])('rounds %d to %d digits', (value, digits, expected) => {
    expect(arithmetic.round(value, digits)).toBeCloseTo(expected, 12);
  });

  it('rounds to 0 to 15 digits', () => {
    expect(arithmetic.round(1, 15)).toBe(1);
    expect(() => arithmetic.round(1, -1)).toThrow(CalculatorError);
    expect(() => arithmetic.round(1, 16)).toThrow(CalculatorError);
  });

  it.each([
    [-3, false],
    [1, false],
    [2, true],
    [3, true],
    [4, false],
    [9, false],
    [97, true],
  ])('knows whether %d is prime', (value, expected) => {
    expect(arithmetic.isPrime(value)).toBe(expected);
  });
});

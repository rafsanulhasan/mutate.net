import { CalculatorError } from './calculator-error.js';

/** 170! is the largest factorial a number holds. */
export const LARGEST_FACTORIAL = 170;

export function divide(left: number, right: number): number {
  if (right === 0) {
    throw new CalculatorError('cannot divide by zero');
  }

  return left / right;
}

/** The remainder, with the sign of the divisor. */
export function modulo(left: number, right: number): number {
  if (right === 0) {
    throw new CalculatorError('cannot divide by zero');
  }

  return left - right * Math.floor(left / right);
}

export function power(value: number, exponent: number): number {
  if (value === 0 && exponent < 0) {
    throw new CalculatorError('cannot divide by zero');
  }

  const result = Math.pow(value, exponent);
  if (Number.isNaN(result)) {
    throw new CalculatorError('the power is not a real number');
  }

  return result;
}

export function squareRoot(value: number): number {
  if (value < 0) {
    throw new CalculatorError('the root of a negative number is not real');
  }

  return Math.sqrt(value);
}

export function logarithm(value: number, numberBase: number): number {
  if (value <= 0 || numberBase <= 0 || numberBase === 1) {
    throw new CalculatorError('the logarithm is not defined');
  }

  return Math.log(value) / Math.log(numberBase);
}

export function factorial(value: number): number {
  if (value < 0 || value !== Math.floor(value) || value > LARGEST_FACTORIAL) {
    throw new CalculatorError(`the factorial needs a whole number from 0 to ${LARGEST_FACTORIAL}`);
  }

  let result = 1;
  for (let i = 2; i <= value; i++) {
    result *= i;
  }

  return result;
}

export function greatestCommonDivisor(left: number, right: number): number {
  let a = Math.abs(left);
  let b = Math.abs(right);
  while (b !== 0) {
    const rest = a % b;
    a = b;
    b = rest;
  }

  return a;
}

export function leastCommonMultiple(left: number, right: number): number {
  if (left === 0 || right === 0) {
    return 0;
  }

  return Math.abs((left / greatestCommonDivisor(left, right)) * right);
}

/** Rounds half away from zero. */
export function round(value: number, digits: number): number {
  if (digits < 0 || digits > 15) {
    throw new CalculatorError('round to 0 to 15 digits');
  }

  const scale = Math.pow(10, digits);
  const shifted = Math.floor(Math.abs(value) * scale + 0.5) / scale;
  return value < 0 ? -shifted : shifted;
}

export function isPrime(value: number): boolean {
  if (value < 2) {
    return false;
  }

  for (let divisor = 2; divisor * divisor <= value; divisor++) {
    if (value % divisor === 0) {
      return false;
    }
  }

  return true;
}

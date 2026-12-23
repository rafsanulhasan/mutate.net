import { CalculatorError } from './calculator-error.js';

type Values = readonly number[];

export function sum(values: Values): number {
  let total = 0;
  for (const value of values) {
    total += value;
  }

  return total;
}

export function mean(values: Values): number {
  requireValues(values);
  return sum(values) / values.length;
}

export function median(values: Values): number {
  requireValues(values);
  const sorted = [...values].sort((a, b) => a - b);
  const middle = Math.floor(sorted.length / 2);
  return sorted.length % 2 === 1 ? sorted[middle]! : (sorted[middle - 1]! + sorted[middle]!) / 2;
}

/** The variance of a whole population. */
export function variance(values: Values): number {
  const average = mean(values);
  let total = 0;
  for (const value of values) {
    total += (value - average) * (value - average);
  }

  return total / values.length;
}

export function standardDeviation(values: Values): number {
  return Math.sqrt(variance(values));
}

export function smallest(values: Values): number {
  requireValues(values);
  let result = values[0]!;
  for (const value of values) {
    if (value < result) {
      result = value;
    }
  }

  return result;
}

export function largest(values: Values): number {
  requireValues(values);
  let result = values[0]!;
  for (const value of values) {
    if (value > result) {
      result = value;
    }
  }

  return result;
}

function requireValues(values: Values): void {
  if (values.length === 0) {
    throw new CalculatorError('at least one value is needed');
  }
}

import { greatestCommonDivisor, leastCommonMultiple, logarithm, round, squareRoot } from './arithmetic.js';
import { CalculatorError } from './calculator-error.js';
import { largest, mean, median, smallest, standardDeviation, sum } from './statistics.js';

/** Calls one of the functions an expression can use, by name. */
export function call(name: string, values: readonly number[]): number {
  switch (name) {
    case 'sqrt':
      return squareRoot(single(name, values));
    case 'abs':
      return Math.abs(single(name, values));
    case 'sin':
      return Math.sin(single(name, values));
    case 'cos':
      return Math.cos(single(name, values));
    case 'tan':
      return Math.tan(single(name, values));
    case 'ln':
      return logarithm(single(name, values), Math.E);
    case 'log':
      requireCount(name, values, 1, 2);
      return logarithm(values[0]!, values.length === 2 ? values[1]! : 10);
    case 'round':
      requireCount(name, values, 1, 2);
      return round(values[0]!, values.length === 2 ? Math.trunc(values[1]!) : 0);
    case 'gcd':
      requireCount(name, values, 2, 2);
      return greatestCommonDivisor(Math.trunc(values[0]!), Math.trunc(values[1]!));
    case 'lcm':
      requireCount(name, values, 2, 2);
      return leastCommonMultiple(Math.trunc(values[0]!), Math.trunc(values[1]!));
    case 'sum':
      return sum(values);
    case 'mean':
      return mean(values);
    case 'median':
      return median(values);
    case 'stdev':
      return standardDeviation(values);
    case 'min':
      return smallest(values);
    case 'max':
      return largest(values);
    default:
      throw new CalculatorError(`unknown function '${name}'`);
  }
}

function single(name: string, values: readonly number[]): number {
  requireCount(name, values, 1, 1);
  return values[0]!;
}

function requireCount(name: string, values: readonly number[], least: number, most: number): void {
  if (values.length < least || values.length > most) {
    throw new CalculatorError(`wrong number of arguments for '${name}'`);
  }
}

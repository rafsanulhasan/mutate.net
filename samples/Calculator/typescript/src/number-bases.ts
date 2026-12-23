import { CalculatorError } from './calculator-error.js';

const DIGITS = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ';

/** Writes a whole number in base 2 to 36. */
export function formatNumber(value: number, numberBase: number): string {
  requireBase(numberBase);
  if (value === 0) {
    return '0';
  }

  let text = '';
  let rest = Math.abs(value);
  while (rest > 0) {
    text = DIGITS.charAt(rest % numberBase) + text;
    rest = Math.floor(rest / numberBase);
  }

  return value < 0 ? `-${text}` : text;
}

/** Reads a whole number in base 2 to 36. */
export function parseNumber(text: string, numberBase: number): number {
  requireBase(numberBase);
  const negative = text.startsWith('-');
  const digits = negative ? text.slice(1) : text;
  if (digits.length === 0) {
    throw new CalculatorError('a number needs digits');
  }

  let value = 0;
  for (const c of digits.toUpperCase()) {
    const digit = DIGITS.indexOf(c);
    if (digit < 0 || digit >= numberBase) {
      throw new CalculatorError(`'${c}' is not a digit in base ${numberBase}`);
    }

    value = value * numberBase + digit;
  }

  return negative ? -value : value;
}

function requireBase(numberBase: number): void {
  if (numberBase < 2 || numberBase > 36) {
    throw new CalculatorError('the base must be 2 to 36');
  }
}

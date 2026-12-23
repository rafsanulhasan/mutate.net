import { CalculatorError } from './calculator-error.js';

export type TokenKind = 'number' | 'name' | 'symbol' | 'end';

/** One piece of an expression, and where it starts. */
export interface Token {
  readonly kind: TokenKind;
  readonly text: string;
  readonly value: number;
  readonly position: number;
}

const SYMBOLS = '+-*/%^!(),=';

/** Splits an expression into numbers, names and symbols. */
export function tokenize(text: string): Token[] {
  const tokens: Token[] = [];
  let position = 0;
  while (position < text.length) {
    const c = text.charAt(position);
    if (c === ' ' || c === '\t') {
      position++;
    } else if (isDigit(c) || c === '.') {
      const end = numberEnd(text, position);
      const number = text.slice(position, end);
      const value = Number(number);
      if (Number.isNaN(value)) {
        throw new CalculatorError(`'${number}' is not a number`);
      }

      tokens.push({ kind: 'number', text: number, value, position });
      position = end;
    } else if (isLetter(c)) {
      let end = position + 1;
      while (end < text.length && (isLetter(text.charAt(end)) || isDigit(text.charAt(end)))) {
        end++;
      }

      tokens.push({ kind: 'name', text: text.slice(position, end), value: 0, position });
      position = end;
    } else if (SYMBOLS.includes(c)) {
      tokens.push({ kind: 'symbol', text: c, value: 0, position });
      position++;
    } else {
      throw new CalculatorError(`unexpected '${c}' at ${position}`);
    }
  }

  tokens.push({ kind: 'end', text: '', value: 0, position: text.length });
  return tokens;
}

/** The end of digits, an optional fraction and an optional exponent ("12.5e-3"). */
function numberEnd(text: string, start: number): number {
  let end = start;
  while (end < text.length && (isDigit(text.charAt(end)) || text.charAt(end) === '.')) {
    end++;
  }

  if (end < text.length && text.charAt(end) === 'e') {
    let digits = end + 1;
    if (digits < text.length && (text.charAt(digits) === '+' || text.charAt(digits) === '-')) {
      digits++;
    }

    if (digits < text.length && isDigit(text.charAt(digits))) {
      end = digits;
      while (end < text.length && isDigit(text.charAt(end))) {
        end++;
      }
    }
  }

  return end;
}

function isDigit(c: string): boolean {
  return c >= '0' && c <= '9';
}

function isLetter(c: string): boolean {
  return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c === '_';
}

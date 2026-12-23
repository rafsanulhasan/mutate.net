import { describe, expect, it } from 'vitest';
import { CalculatorError } from '../../src/calculator-error.js';
import { formatNumber, parseNumber } from '../../src/number-bases.js';

describe('number bases', () => {
  it.each([
    [10, 2, '1010'],
    [255, 16, 'FF'],
    [-255, 16, '-FF'],
    [35, 36, 'Z'],
    [0, 2, '0'],
  ])('formats and parses %d in base %d', (value, numberBase, text) => {
    expect(formatNumber(value, numberBase)).toBe(text);
    expect(parseNumber(text, numberBase)).toBe(value);
  });

  it('parses lower case', () => {
    expect(parseNumber('ff', 16)).toBe(255);
  });

  it.each([
    ['', 10, 'a number needs digits'],
    ['-', 10, 'a number needs digits'],
    ['12', 2, "'2' is not a digit in base 2"],
    ['1?', 10, "'?' is not a digit in base 10"],
    ['1', 1, 'the base must be 2 to 36'],
    ['1', 37, 'the base must be 2 to 36'],
  ])('rejects "%s" in base %d', (text, numberBase, message) => {
    expect(() => parseNumber(text, numberBase)).toThrow(new CalculatorError(message));
  });

  it('formats in base 2 to 36 only', () => {
    expect(() => formatNumber(1, 1)).toThrow(CalculatorError);
    expect(() => formatNumber(1, 37)).toThrow(CalculatorError);
  });
});

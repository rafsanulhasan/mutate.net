import { describe, expect, it } from 'vitest';
import { decimalPlaces, divideHalfEven, formatMoney, parseAmount, toAmount, toMinor } from '../../src/money';

describe('money', () => {
  it.each([
    ['12', 'EUR', 1200],
    ['12.5', 'EUR', 1250],
    [' 1,234.56 ', 'USD', 123456],
    ['1234567.89', 'EUR', 123456789],
    ['0.01', 'EUR', 1],
    ['1,500', 'JPY', 1500],
    ['0', 'EUR', 0],
  ])('reads "%s" as an amount in %s', (text, currency, minor) => {
    expect(parseAmount(text, currency)).toBe(minor);
  });

  it.each([
    ['', 'EUR'],
    ['ten', 'EUR'],
    ['-5', 'EUR'],
    ['5 euros', 'EUR'],
    ['1.234', 'EUR'],
    ['1.', 'EUR'],
    ['1.5', 'JPY'],
    ['12,34', 'EUR'],
  ])('does not read "%s" as an amount in %s', (text, currency) => {
    expect(parseAmount(text, currency)).toBeUndefined();
  });

  it('knows the smallest unit of a currency', () => {
    expect([decimalPlaces('EUR'), decimalPlaces('JPY')]).toEqual([2, 0]);
    expect([toMinor(1.15, 'EUR'), toMinor(115, 'JPY')]).toEqual([115, 115]);
    expect([toAmount(115, 'EUR'), toAmount(115, 'JPY')]).toEqual([1.15, 115]);
  });

  it('formats amounts', () => {
    expect(formatMoney(123456, 'EUR')).toBe('€1,234.56');
    expect(formatMoney(123456, 'JPY')).toBe('¥123,456');
  });

  it.each([
    [10, 4, 2],
    [14, 4, 4],
    [11, 4, 3],
    [9, 4, 2],
    [8, 4, 2],
    [0, 4, 0],
  ])('divides %d by %d to %d, halves to even', (dividend, divisor, expected) => {
    expect(divideHalfEven(dividend, divisor)).toBe(expected);
  });
});

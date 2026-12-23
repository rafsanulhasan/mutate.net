import { divideHalfEven, formatCents, isWholeCents, toCents } from './money';

describe('money', () => {
  it('turns euros into cents', () => {
    expect(toCents(1234.56)).toBe(123456);
  });

  it('does not lose a cent to floating point', () => {
    expect(toCents(1.15)).toBe(115); // 1.15 * 100 is 114.99999999999999
  });

  it('knows an amount in whole cents', () => {
    expect(isWholeCents(1.15)).toBeTrue();
    expect(isWholeCents(1_499_999.99)).toBeTrue();
  });

  it('knows an amount with a fraction of a cent', () => {
    expect(isWholeCents(1.155)).toBeFalse();
    expect(isWholeCents(0.001)).toBeFalse();
  });

  for (const [cents, text] of [
    [0, '€0.00'],
    [5, '€0.05'],
    [123450, '€1,234.50'],
    [150000000, '€1,500,000.00'],
  ] as const) {
    it(`shows ${cents} cents as ${text}`, () => {
      expect(formatCents(cents)).toBe(text);
    });
  }
});

describe('divideHalfEven', () => {
  for (const [dividend, divisor, expected, why] of [
    [12, 4, 3, 'without a remainder'],
    [13, 4, 3, 'down below a half'],
    [15, 4, 4, 'up above a half'],
    [10, 4, 2, 'a half down to an even number'],
    [14, 4, 4, 'a half up to an even number'],
    [2, 4, 0, 'a half down to zero'],
    [0, 4, 0, 'nothing to zero'],
  ] as const) {
    it(`rounds ${why}: ${dividend} / ${divisor} is ${expected}`, () => {
      expect(divideHalfEven(dividend, divisor)).toBe(expected);
    });
  }

  it('is exact for the largest mortgage', () => {
    // 1,500,000.00 at 9.4501% is 11,812.625 a month; the half goes to the even cent.
    expect(divideHalfEven(150_000_000 * 94_501, 12_000_000)).toBe(1_181_262);
  });
});

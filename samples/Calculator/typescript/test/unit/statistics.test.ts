import { describe, expect, it } from 'vitest';
import { CalculatorError } from '../../src/calculator-error.js';
import * as statistics from '../../src/statistics.js';

describe('statistics', () => {
  it('sums and averages', () => {
    expect(statistics.sum([1, 2, 3, 4])).toBe(10);
    expect(statistics.sum([])).toBe(0);
    expect(statistics.mean([1, 2, 3, 4])).toBe(2.5);
  });

  it('takes the middle, or the mean of the two middle values, as the median', () => {
    expect(statistics.median([5, 3, 1])).toBe(3);
    expect(statistics.median([9, 1, 3, 5])).toBe(4);
  });

  it('measures spread', () => {
    expect(statistics.variance([2, 4, 4, 4, 5, 5, 7, 9])).toBe(4);
    expect(statistics.standardDeviation([2, 4, 4, 4, 5, 5, 7, 9])).toBe(2);
  });

  it('finds the ends', () => {
    expect(statistics.smallest([2, -1, 4])).toBe(-1);
    expect(statistics.largest([2, 4, -1])).toBe(4);
  });

  it('needs values', () => {
    for (const figure of [statistics.mean, statistics.median, statistics.variance, statistics.smallest, statistics.largest]) {
      expect(() => figure([])).toThrow(CalculatorError);
    }
  });
});

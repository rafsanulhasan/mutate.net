import { beforeEach, describe, expect, it } from 'vitest';
import { CalculatorError } from '../../src/calculator-error.js';
import { CalculatorSession } from '../../src/calculator-session.js';
import { formatNumber, parseNumber } from '../../src/number-bases.js';

// Whole worksheets typed into one calculator, line by line, the way its user does. They go through the tokenizer, the
// parser, the functions and the arithmetic together, and check what the user reads when a line is wrong.
describe('worksheet', () => {
  let session: CalculatorSession;
  const type = (...lines: string[]) => lines.map((line) => session.evaluate(line));

  beforeEach(() => {
    session = new CalculatorSession();
  });

  it('works out a right triangle', () => {
    expect(type('a = 3', 'b = 4', 'c = sqrt(a ^ 2 + b ^ 2)', 'round(sin(1) ^ 2 + cos(1) ^ 2, 12)', 'cos(1)', 'c * +-2')).toEqual([
      3, 4, 5, 1, 0.5403023058681398, -10,
    ]);
  });

  it('works out a loan of 1000 over 3 years', () => {
    type('rate = 0.069 / 12', 'growth = (1 + rate) ^ 36', 'payment = round(1000 * rate * growth / (growth - 1), 2)');
    expect(session.answer).toBe(30.83);
    session.memoryAdd();
    expect(session.evaluate('round(payment * 36 - 1000, 2)')).toBe(109.88);
    expect(session.memoryRecall()).toBe(30.83);
    expect(session.history).toHaveLength(4);
  });

  it('uses the constants for circles and growth', () => {
    expect(type('A = 2', 'round(pi * A ^ 2, 2)', 'round(e ^ A, 2)')).toEqual([2, 12.57, 7.39]);
  });

  it('writes an answer in other bases', () => {
    const answer = session.evaluate('2 ^ 8 - 1');
    expect(formatNumber(answer, 2)).toBe('11111111');
    expect(formatNumber(answer, 16)).toBe('FF');
    expect(parseNumber('ff', 16)).toBe(session.answer);
  });

  it('works with whole numbers', () => {
    expect(type('lcm(0, 0)', 'lcm(0, 5)', 'lcm(5, 0)', 'gcd(0, 7)', 'lcm(-4, 6)', '5!')).toEqual([0, 0, 0, 7, 12, 120]);
  });

  it.each([
    ['sqrt(-1)', 'the root of a negative number is not real'],
    ['ln(0)', 'the logarithm is not defined'],
    ['log(2, 1)', 'the logarithm is not defined'],
    ['(-1)!', 'the factorial needs a whole number from 0 to 170'],
    ['171!', 'the factorial needs a whole number from 0 to 170'],
    ['2.5!', 'the factorial needs a whole number from 0 to 170'],
    ['(-8) ^ 0.5', 'the power is not a real number'],
    ['round(1, 16)', 'round to 0 to 15 digits'],
    ['round(1, -1)', 'round to 0 to 15 digits'],
    ['round(1, 2, 3)', "wrong number of arguments for 'round'"],
    ['round()', "wrong number of arguments for 'round'"],
    ['log()', "wrong number of arguments for 'log'"],
    ['lcm(1)', "wrong number of arguments for 'lcm'"],
    ['lcm(1, 2, 3)', "wrong number of arguments for 'lcm'"],
    ['gcd(1, 2, 3)', "wrong number of arguments for 'gcd'"],
    ['mean()', 'at least one value is needed'],
    ['min()', 'at least one value is needed'],
    ['max()', 'at least one value is needed'],
    ['median()', 'at least one value is needed'],
    ['stdev()', 'at least one value is needed'],
    ['1.2.3', "'1.2.3' is not a number"],
    ['2 $ 3', "unexpected '$' at 2"],
  ])('explains the mistake in %s and leaves the worksheet as it was', (line, message) => {
    type('x = 5');
    expect(() => session.evaluate(line)).toThrow(new CalculatorError(message));
    expect(() => session.evaluate(`x = ${line}`)).toThrow(CalculatorError);
    expect(session.answer).toBe(5);
    expect(session.evaluate('x')).toBe(5);
    expect(session.history.map((h) => h.expression)).toEqual(['x = 5', 'x']);
  });
});

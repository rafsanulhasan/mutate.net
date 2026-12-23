import { describe, expect, it } from 'vitest';
import { quoteTransfer } from '../../src/quote';

describe('transfer quote', () => {
  it.each([
    ['a plain transfer is free', 10000, 'EUR', 'EUR', 1, false, { fee: 0, debit: 10000, credit: 10000 }],
    ['an instant transfer costs 0.50', 10000, 'EUR', 'EUR', 1, true, { fee: 50, debit: 10050, credit: 10000 }],
    ['a foreign transfer costs at least 2.00', 10000, 'EUR', 'USD', 1.08, false, { fee: 200, debit: 10200, credit: 10800 }],
    ['a large foreign transfer costs 0.25 %', 200000, 'EUR', 'USD', 1.08, true, { fee: 550, debit: 200550, credit: 216000 }],
    ['yen have no decimals', 10050, 'EUR', 'JPY', 163.5, false, { fee: 200, debit: 10250, credit: 16432 }],
    ['yen are paid in whole yen', 10000, 'JPY', 'EUR', 0.0061, false, { fee: 25, debit: 10025, credit: 6100 }],
    ['too little to convert', 1, 'JPY', 'EUR', 0.0041, false, { fee: 2, debit: 3, credit: 0 }],
  ])('%s', (_, amount, from, to, rate, instant, expected) => {
    expect(quoteTransfer(amount, from, to, rate, instant)).toEqual(expected);
  });
});

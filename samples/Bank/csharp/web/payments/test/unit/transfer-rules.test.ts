import { describe, expect, it } from 'vitest';
import type { Account } from '../../src/api';
import { checkTransfer, type Draft } from '../../src/transfer-rules';

const account = (id: string, currency = 'EUR', available = 100): Account => ({ id, currency, balance: available, available, status: 'Open' });
const draft: Draft = { from: account('a'), to: account('b'), amount: '50', reference: 'Rent', instant: false };
const quote = { fee: 0, debit: 5000, credit: 5000 };

describe('transfer rules', () => {
  it('accepts a complete transfer, up to all that is available', () => {
    expect(checkTransfer(draft, quote)).toEqual({});
    expect(checkTransfer(draft, { ...quote, debit: 10000 })).toEqual({});
    expect(checkTransfer({ ...draft, reference: 'x'.repeat(140) }, undefined)).toEqual({});
  });

  it.each<[string, Partial<Draft>, object]>([
    ['no account', { to: undefined }, { to: 'Pick an account to pay to.' }],
    ['the same account', { to: account('a') }, { to: 'Pick two different accounts.' }],
    ['no amount', { amount: '' }, { amount: 'Enter an amount, such as 12.50.' }],
    ['nothing', { amount: '0.00' }, { amount: 'Enter an amount, such as 12.50.' }],
    ['no reference', { reference: '  ' }, { reference: 'Say what the transfer is for.' }],
    ['a long reference', { reference: 'x'.repeat(141) }, { reference: 'Use at most 140 characters.' }],
  ])('refuses %s', (_, change, expected) => {
    expect(checkTransfer({ ...draft, ...change }, quote)).toEqual(expected);
  });

  it('refuses more than is available, fee included, and less than nothing', () => {
    expect(checkTransfer(draft, { ...quote, debit: 10001 })).toEqual({ amount: 'Only €100.00 is available.' });
    expect(checkTransfer(draft, { ...quote, credit: 0 })).toEqual({ amount: 'The amount is too small to convert.' });
  });
});

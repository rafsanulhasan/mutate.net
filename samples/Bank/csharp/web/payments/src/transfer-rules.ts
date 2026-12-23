import type { Account } from './api';
import { formatMoney, parseAmount, toMinor } from './money';
import type { Quote } from './quote';

export const LONGEST_REFERENCE = 140;

/** What the customer typed. */
export interface Draft {
  from: Account;
  to: Account | undefined;
  amount: string;
  reference: string;
  instant: boolean;
}

export type Mistakes = Partial<Record<'to' | 'amount' | 'reference', string>>;

/** Checks a transfer before it is sent; the bank checks it again. */
export function checkTransfer(draft: Draft, quote: Quote | undefined): Mistakes {
  const mistakes: Mistakes = {};
  const { currency } = draft.from;
  if (draft.to === undefined) {
    mistakes.to = 'Pick an account to pay to.';
  } else if (draft.to.id === draft.from.id) {
    mistakes.to = 'Pick two different accounts.';
  }

  const amount = parseAmount(draft.amount, currency);
  if (amount === undefined || amount === 0) {
    mistakes.amount = 'Enter an amount, such as 12.50.';
  } else if (quote !== undefined && quote.debit > toMinor(draft.from.available, currency)) {
    mistakes.amount = `Only ${formatMoney(toMinor(draft.from.available, currency), currency)} is available.`;
  } else if (quote !== undefined && quote.credit === 0) {
    mistakes.amount = 'The amount is too small to convert.';
  }

  const length = draft.reference.trim().length;
  if (length === 0) {
    mistakes.reference = 'Say what the transfer is for.';
  } else if (length > LONGEST_REFERENCE) {
    mistakes.reference = `Use at most ${LONGEST_REFERENCE} characters.`;
  }

  return mistakes;
}

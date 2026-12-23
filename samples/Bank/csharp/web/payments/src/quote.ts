import { decimalPlaces, divideHalfEven, type Minor } from './money';

/** What a transfer costs and brings, worked out the way the bank does it. */
export interface Quote {
  fee: Minor;
  debit: Minor;
  credit: Minor;
}

const INSTANT_FEE = 0.5;
const MINIMUM_FOREIGN_FEE = 2;
const FOREIGN_FEE_PER_10000 = 25;
const RATE_SCALE = 1_000_000;

export function quoteTransfer(amount: Minor, from: string, to: string, rate: number, instant: boolean): Quote {
  const unit = 10 ** decimalPlaces(from);
  let fee = instant ? INSTANT_FEE * unit : 0;
  if (from !== to) {
    fee += Math.max(MINIMUM_FOREIGN_FEE * unit, divideHalfEven(amount * FOREIGN_FEE_PER_10000, 10000));
  }

  const credit = divideHalfEven(amount * Math.round(rate * RATE_SCALE) * 10 ** decimalPlaces(to), RATE_SCALE * unit);
  return { fee, debit: amount + fee, credit };
}

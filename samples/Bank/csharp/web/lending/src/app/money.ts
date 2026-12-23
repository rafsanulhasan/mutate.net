/** Amounts are whole cents everywhere but in the messages of the API, which hold euros. */
export type Cents = number;

const euros = new Intl.NumberFormat('en', { style: 'currency', currency: 'EUR' });

export function toCents(amount: number): Cents {
  return Math.round(amount * 100);
}

/** True when the amount has no fraction of a cent. */
export function isWholeCents(amount: number): boolean {
  return toCents(amount) / 100 === amount;
}

export function formatCents(cents: Cents): string {
  return euros.format(cents / 100);
}

/**
 * Divides two whole numbers, both zero or more, and rounds half to even, as Math.Round does in C#.
 * Exact while the dividend is a safe integer.
 */
export function divideHalfEven(dividend: number, divisor: number): number {
  const remainder = dividend % divisor;
  const quotient = (dividend - remainder) / divisor;
  const roundUp = remainder * 2 > divisor || (remainder * 2 === divisor && quotient % 2 === 1);
  return roundUp ? quotient + 1 : quotient;
}

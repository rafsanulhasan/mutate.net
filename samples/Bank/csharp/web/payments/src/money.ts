/** An amount in the smallest unit of its currency: cents, or whole yen. */
export type Minor = number;

const AMOUNT = /^\d{1,3}(,?\d{3})*(\.\d+)?$/;

export function decimalPlaces(currency: string): number {
  return currency === 'JPY' ? 0 : 2;
}

/** Reads "1,234.5" as an amount, or nothing when it is no amount or finer than the currency allows. */
export function parseAmount(text: string, currency: string): Minor | undefined {
  const trimmed = text.trim();
  if (!AMOUNT.test(trimmed)) {
    return undefined;
  }

  const [whole = '', fraction = ''] = trimmed.replaceAll(',', '').split('.');
  const places = decimalPlaces(currency);
  if (fraction.length > places) {
    return undefined;
  }

  return Number(whole + fraction.padEnd(places, '0'));
}

export function toMinor(amount: number, currency: string): Minor {
  return Math.round(amount * 10 ** decimalPlaces(currency));
}

export function toAmount(minor: Minor, currency: string): number {
  return minor / 10 ** decimalPlaces(currency);
}

export function formatMoney(minor: Minor, currency: string): string {
  return new Intl.NumberFormat('en', { style: 'currency', currency }).format(toAmount(minor, currency));
}

/** Divides two whole numbers of zero or more and rounds half to even, as Math.Round does in C#. */
export function divideHalfEven(dividend: number, divisor: number): number {
  const rest = dividend % divisor;
  const quotient = (dividend - rest) / divisor;
  const up = rest * 2 > divisor || (rest * 2 === divisor && quotient % 2 === 1);
  return up ? quotient + 1 : quotient;
}

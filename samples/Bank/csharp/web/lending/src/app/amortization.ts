import { Cents, divideHalfEven } from './money';

export interface LoanTerms {
  readonly amount: Cents;
  readonly payment: Cents;
  /** Yearly rate as a fraction: 0.034 is 3.4%. */
  readonly rate: number;
  readonly termMonths: number;
}

export interface Totals {
  readonly payment: Cents;
  readonly interest: Cents;
  readonly principal: Cents;
}

export interface Instalment extends Totals {
  readonly month: number;
  readonly remaining: Cents;
}

export interface LoanYear extends Totals {
  readonly year: number;
  readonly remaining: Cents;
  readonly instalments: readonly Instalment[];
}

/** Rates are whole millionths in the calculation, so that no cent is lost to floating point. */
const RATE_SCALE = 1_000_000;

/** The schedule as the calculators of Bank.Application make it; the last payment settles what is left. */
export function amortize(loan: LoanTerms): Instalment[] {
  const scaledRate = Math.round(loan.rate * RATE_SCALE);
  const lines: Instalment[] = [];
  let remaining = loan.amount;
  for (let month = 1; month <= loan.termMonths; month++) {
    const interest = divideHalfEven(remaining * scaledRate, 12 * RATE_SCALE);
    const principal = month === loan.termMonths ? remaining : loan.payment - interest;
    remaining -= principal;
    lines.push({ month, payment: principal + interest, interest, principal, remaining });
  }
  return lines;
}

export function totalsOf(lines: readonly Totals[]): Totals {
  return {
    payment: sum(lines, (line) => line.payment),
    interest: sum(lines, (line) => line.interest),
    principal: sum(lines, (line) => line.principal),
  };
}

/** Groups instalments by loan year; the last year may be shorter. */
export function byYear(lines: readonly Instalment[]): LoanYear[] {
  const years: LoanYear[] = [];
  for (let start = 0; start < lines.length; start += 12) {
    const instalments = lines.slice(start, start + 12);
    years.push({
      ...totalsOf(instalments),
      year: years.length + 1,
      remaining: instalments[instalments.length - 1].remaining,
      instalments,
    });
  }
  return years;
}

function sum(lines: readonly Totals[], pick: (line: Totals) => Cents): Cents {
  return lines.reduce((total, line) => total + pick(line), 0);
}

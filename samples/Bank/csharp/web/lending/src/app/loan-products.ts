import { Cents, formatCents, isWholeCents, toCents } from './money';

export type LoanKind = 'mortgage' | 'personal' | 'car';

/** A loan and its limits, the same as in the validators of Bank.Application. */
export interface LoanProduct {
  readonly kind: LoanKind;
  readonly name: string;
  readonly maxAmount: Cents;
  readonly minTerm: number;
  readonly maxTerm: number;
}

const PRODUCTS: Readonly<Record<LoanKind, LoanProduct>> = {
  mortgage: {
    kind: 'mortgage',
    name: 'Mortgage',
    maxAmount: 1_500_000_00,
    minTerm: 60,
    maxTerm: 360,
  },
  personal: {
    kind: 'personal',
    name: 'Personal loan',
    maxAmount: 75_000_00,
    minTerm: 6,
    maxTerm: 96,
  },
  car: { kind: 'car', name: 'Car loan', maxAmount: 120_000_00, minTerm: 12, maxTerm: 84 },
};

export const LOAN_PRODUCTS: readonly LoanProduct[] = Object.values(PRODUCTS);

export function productOf(kind: LoanKind): LoanProduct {
  return PRODUCTS[kind];
}

/** What is wrong with an amount in euros, or null when the product allows it. */
export function amountProblem(amount: number | null, product: LoanProduct): string | null {
  if (amount === null) {
    return 'Enter an amount.';
  }
  if (amount <= 0) {
    return 'The amount must be positive.';
  }
  if (toCents(amount) > product.maxAmount) {
    return `The amount may not exceed ${formatCents(product.maxAmount)}.`;
  }
  return isWholeCents(amount) ? null : 'The amount may not have more than two decimals.';
}

/** What is wrong with a term in months, or null when the product allows it. */
export function termProblem(months: number | null, product: LoanProduct): string | null {
  if (months === null) {
    return 'Enter a term.';
  }
  if (!Number.isInteger(months)) {
    return 'The term must be a whole number of months.';
  }
  return months >= product.minTerm && months <= product.maxTerm
    ? null
    : `The term must be ${product.minTerm} to ${product.maxTerm} months.`;
}

import { amountProblem, LOAN_PRODUCTS, LoanKind, productOf, termProblem } from './loan-products';

describe('loan products', () => {
  it('are offered in a fixed order', () => {
    expect(LOAN_PRODUCTS.map((product) => product.name)).toEqual([
      'Mortgage',
      'Personal loan',
      'Car loan',
    ]);
  });

  it('are found by kind', () => {
    for (const product of LOAN_PRODUCTS) {
      expect(productOf(product.kind)).toBe(product);
    }
  });
});

describe('amountProblem', () => {
  const car = productOf('car');

  it('asks for an amount', () => {
    expect(amountProblem(null, car)).toBe('Enter an amount.');
  });

  it('refuses zero and less', () => {
    expect(amountProblem(0, car)).toBe('The amount must be positive.');
    expect(amountProblem(-0.01, car)).toBe('The amount must be positive.');
  });

  it('accepts a single cent', () => {
    expect(amountProblem(0.01, car)).toBeNull();
  });

  it('refuses a fraction of a cent', () => {
    expect(amountProblem(100.005, car)).toBe('The amount may not have more than two decimals.');
  });

  for (const [kind, max, text] of [
    ['mortgage', 1_500_000, '€1,500,000.00'],
    ['personal', 75_000, '€75,000.00'],
    ['car', 120_000, '€120,000.00'],
  ] as const) {
    it(`accepts up to ${text} for ${kind}`, () => {
      expect(amountProblem(max, productOf(kind))).toBeNull();
      expect(amountProblem(max + 0.01, productOf(kind))).toBe(`The amount may not exceed ${text}.`);
    });
  }
});

describe('termProblem', () => {
  it('asks for a term', () => {
    expect(termProblem(null, productOf('car'))).toBe('Enter a term.');
  });

  it('refuses part of a month', () => {
    expect(termProblem(24.5, productOf('car'))).toBe('The term must be a whole number of months.');
  });

  const limits: [LoanKind, number, number][] = [
    ['mortgage', 60, 360],
    ['personal', 6, 96],
    ['car', 12, 84],
  ];
  for (const [kind, min, max] of limits) {
    it(`accepts ${min} to ${max} months for ${kind}`, () => {
      const product = productOf(kind);
      const problem = `The term must be ${min} to ${max} months.`;
      expect(termProblem(min, product)).toBeNull();
      expect(termProblem(max, product)).toBeNull();
      expect(termProblem(min - 1, product)).toBe(problem);
      expect(termProblem(max + 1, product)).toBe(problem);
    });
  }
});

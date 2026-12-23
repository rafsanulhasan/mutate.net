import { amortize, byYear, totalsOf } from './amortization';

// The expected figures are those of PersonalLoanCalculator.Schedule(12000m, 18, 0.064m).
const loan = { amount: 1_200_000, payment: 70_095, rate: 0.064, termMonths: 18 };

describe('amortize', () => {
  it('has a line for every month', () => {
    expect(amortize(loan).map((line) => line.month)).toEqual(
      Array.from({ length: 18 }, (_, index) => index + 1),
    );
  });

  it('splits a payment into interest and principal', () => {
    const [first, second] = amortize(loan);
    expect(first).toEqual({
      month: 1,
      payment: 70_095,
      interest: 6_400,
      principal: 63_695,
      remaining: 1_136_305,
    });
    expect(second).toEqual({
      month: 2,
      payment: 70_095,
      interest: 6_060,
      principal: 64_035,
      remaining: 1_072_270,
    });
  });

  it('settles what is left with the last payment', () => {
    expect(amortize(loan)[17]).toEqual({
      month: 18,
      payment: 70_102,
      interest: 372,
      principal: 69_730,
      remaining: 0,
    });
  });

  it('rounds half a cent of interest to the even cent', () => {
    // At 6% a year the interest is half a percent a month: 0.5, 1.5 and 2.5 cents.
    const interest = (amount: number) =>
      amortize({ amount, payment: 50, rate: 0.06, termMonths: 12 })[0].interest;
    expect([100, 300, 500].map(interest)).toEqual([0, 2, 2]);
  });

  it('charges no interest at a rate of zero', () => {
    const lines = amortize({ amount: 1_000, payment: 333, rate: 0, termMonths: 3 });
    expect(lines.map((line) => line.interest)).toEqual([0, 0, 0]);
    expect(lines.map((line) => line.payment)).toEqual([333, 333, 334]);
  });

  it('is empty without a term', () => {
    expect(amortize({ ...loan, termMonths: 0 })).toEqual([]);
  });
});

describe('totalsOf', () => {
  it('adds up payment, interest and principal', () => {
    expect(totalsOf(amortize(loan))).toEqual({
      payment: 1_261_717,
      interest: 61_717,
      principal: 1_200_000,
    });
  });

  it('is zero without lines', () => {
    expect(totalsOf([])).toEqual({ payment: 0, interest: 0, principal: 0 });
  });
});

describe('byYear', () => {
  it('gives subtotals per year, the last one shorter', () => {
    const lines = amortize(loan);
    expect(byYear(lines)).toEqual([
      {
        year: 1,
        payment: 841_140,
        interest: 53_975,
        principal: 787_165,
        remaining: 412_835,
        instalments: lines.slice(0, 12),
      },
      {
        year: 2,
        payment: 420_577,
        interest: 7_742,
        principal: 412_835,
        remaining: 0,
        instalments: lines.slice(12),
      },
    ]);
  });

  it('does not add an empty year after a full one', () => {
    expect(byYear(amortize({ ...loan, termMonths: 24 })).map((year) => year.year)).toEqual([1, 2]);
  });

  it('is empty without instalments', () => {
    expect(byYear([])).toEqual([]);
  });
});

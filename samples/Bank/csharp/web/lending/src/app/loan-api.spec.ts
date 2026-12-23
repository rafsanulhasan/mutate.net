import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Customer, LoanApi, LoanOffer, QuoteOutcome, QuoteRequest } from './loan-api';

describe('LoanApi', () => {
  const request: QuoteRequest = { kind: 'car', customerId: 'c1', amount: 20_000, termMonths: 60 };
  let api: LoanApi;
  let backend: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(LoanApi);
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => backend.verify());

  function outcomes(): QuoteOutcome[] {
    const seen: QuoteOutcome[] = [];
    api.quote(request).subscribe((outcome) => seen.push(outcome));
    return seen;
  }

  it('gets the customers', () => {
    const customers: Customer[] = [
      {
        id: 'c1',
        name: 'Alex',
        country: 'NL',
        risk: 'Low',
        segment: 'Retail',
        monthlyIncome: 4000,
      },
    ];
    let seen: Customer[] = [];
    api.customers().subscribe((all) => (seen = all));

    backend.expectOne({ method: 'GET', url: '/api/customers' }).flush(customers);

    expect(seen).toEqual(customers);
  });

  it('posts an application in euros to the address of the loan', () => {
    outcomes();

    const { request: sent } = backend.expectOne('/api/loans/car/quote');
    expect(sent.method).toBe('POST');
    expect(sent.body).toEqual({
      customerId: 'c1',
      amount: 20_000,
      termMonths: 60,
      currency: 'EUR',
    });
  });

  it('gives the offer', () => {
    const offer: LoanOffer = {
      amount: 20_000,
      termMonths: 60,
      rate: 0.055,
      monthlyPayment: 382.02,
      tier: 'Silver',
      manualReview: false,
    };
    const seen = outcomes();

    backend.expectOne('/api/loans/car/quote').flush(offer);

    expect(seen).toEqual([{ status: 'offered', offer }]);
  });

  for (const status of [404, 422]) {
    it(`gives the problems of a ${status}`, () => {
      const problems = [{ code: 'some.code', message: 'Some reason.' }];
      const seen = outcomes();

      backend.expectOne('/api/loans/car/quote').flush(problems, { status, statusText: 'No' });

      expect(seen).toEqual([{ status: 'refused', problems }]);
    });
  }

  for (const [why, status, body] of [
    ['a 404 without problems', 404, 'Not Found'],
    ['a list with another status', 500, [{ code: 'x', message: 'x' }]],
  ] as const) {
    it(`does not take ${why} for an answer`, () => {
      const seen = outcomes();

      backend
        .expectOne('/api/loans/car/quote')
        .flush(typeof body === 'string' ? body : [...body], { status, statusText: 'No' });

      const message = `The bank could not make an offer (status ${status}).`;
      expect(seen).toEqual([{ status: 'refused', problems: [{ code: 'api.failed', message }] }]);
    });
  }

  it('says that the bank cannot be reached', () => {
    const seen = outcomes();

    backend.expectOne('/api/loans/car/quote').error(new ProgressEvent('error'));

    const message = 'The bank cannot be reached. Try again later.';
    expect(seen).toEqual([{ status: 'refused', problems: [{ code: 'api.unreachable', message }] }]);
  });
});

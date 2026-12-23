import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { LendingPage } from './lending-page';
import { LoanOffer } from './loan-api';

const customers = [
  {
    id: 'c1',
    name: 'Alex Example',
    country: 'NL',
    risk: 'Low',
    segment: 'Retail',
    monthlyIncome: 4000,
  },
  {
    id: 'c2',
    name: 'Sam Sample',
    country: 'NL',
    risk: 'Low',
    segment: 'Premier',
    monthlyIncome: 9000,
  },
];

const offer: LoanOffer = {
  amount: 12_000,
  termMonths: 18,
  rate: 0.064,
  monthlyPayment: 700.95,
  tier: 'Silver',
  manualReview: false,
};

/** The page as a user sees it. */
class Page {
  private readonly fixture: ComponentFixture<LendingPage> = TestBed.createComponent(LendingPage);
  private readonly root = this.fixture.nativeElement as HTMLElement;

  /** Lets signals, resources and the template catch up, also while a request is pending. */
  async settle(): Promise<void> {
    TestBed.tick();
    await new Promise((resolve) => setTimeout(resolve));
    TestBed.tick();
  }

  has(selector: string): boolean {
    return this.root.querySelector(selector) !== null;
  }

  find<T extends HTMLElement>(selector: string): T {
    const element = this.root.querySelector<T>(selector);
    if (element === null) {
      throw new Error(`The page has no ${selector}.`);
    }
    return element;
  }

  text(selector: string): string {
    return textOf(this.find(selector));
  }

  texts(selector: string): string[] {
    return [...this.root.querySelectorAll(selector)].map(textOf);
  }

  /** The rows of the schedule in a part of the table, their cells parted by a space. */
  rows(selector: string): string[] {
    return [...this.root.querySelectorAll<HTMLTableRowElement>(selector)].map((row) =>
      [...row.cells].map(textOf).join(' ').trim(),
    );
  }

  async type(selector: string, value: string): Promise<void> {
    const field = this.find<HTMLInputElement>(selector);
    field.value = value;
    field.dispatchEvent(new Event('input'));
    field.dispatchEvent(new Event('blur'));
    await this.settle();
  }

  async choose(selector: string, label: string): Promise<void> {
    const list = this.find<HTMLSelectElement>(selector);
    list.selectedIndex = [...list.options].findIndex((option) => textOf(option) === label);
    list.dispatchEvent(new Event('change'));
    await this.settle();
  }

  async click(selector: string): Promise<void> {
    this.find(selector).click();
    await this.settle();
  }

  async fillIn(): Promise<void> {
    await this.choose('#customer', 'Alex Example (Retail)');
    await this.choose('#kind', 'Personal loan');
    await this.type('#amount', '12000');
    await this.type('#term', '18');
  }
}

function textOf(element: Element): string {
  return (element.textContent ?? '').replace(/\s+/g, ' ').trim();
}

describe('LendingPage', () => {
  const quoteUrl = '/api/loans/personal/quote';
  const submit = 'button[type=submit]';
  let backend: HttpTestingController;
  let page: Page;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    backend = TestBed.inject(HttpTestingController);
    page = new Page();
    await page.settle();
  });

  afterEach(() => backend.verify());

  describe('while the customers load', () => {
    it('says so and shows no form', async () => {
      expect(page.text('.loading')).toBe('Loading customers');
      expect(page.has('form')).toBeFalse();
      backend.expectOne('/api/customers');
    });

    it('offers to try again after a failure', async () => {
      backend.expectOne('/api/customers').flush('', { status: 500, statusText: 'No' });
      await page.settle();
      expect(page.text('[role=alert]')).toContain('The customers could not be loaded.');
      expect(page.has('form')).toBeFalse();

      await page.click('[role=alert] button');
      backend.expectOne('/api/customers').flush(customers);
      await page.settle();
      expect(page.has('[role=alert]')).toBeFalse();
      expect(page.has('form')).toBeTrue();
    });
  });

  describe('with customers', () => {
    beforeEach(async () => {
      backend.expectOne('/api/customers').flush(customers);
      await page.settle();
    });

    async function answer(body: LoanOffer | object[], status = 200): Promise<void> {
      backend.expectOne(quoteUrl).flush(body, { status, statusText: 'Answer' });
      await page.settle();
    }

    function expectNothingSent(): void {
      backend.expectNone(({ url }) => url.startsWith('/api/loans/'));
      expect(page.has('.loading')).toBeFalse();
    }

    it('lists the customers and the loans', () => {
      expect(page.texts('#customer option')).toEqual([
        'Pick a customer',
        'Alex Example (Retail)',
        'Sam Sample (Premier)',
      ]);
      expect(page.texts('#kind option')).toEqual(['Mortgage', 'Personal loan', 'Car loan']);
      expect(page.has('.loading')).toBeFalse();
    });

    it('starts without complaints and with the limits of a mortgage', () => {
      expect(page.texts('.field .error')).toEqual(['', '', '']);
      expect(page.find<HTMLSelectElement>('#kind').value).toBe('mortgage');
      expect(page.text('#amount-hint')).toBe('Up to €1,500,000.00');
      expect(page.text('#term-hint')).toBe('60 to 360');
      expect(page.find('#amount').getAttribute('aria-invalid')).toBe('false');
    });

    it('asks for what is missing and sends nothing', async () => {
      await page.click(submit);

      expect(page.text('#customer-problem')).toBe('Pick a customer.');
      expect(page.text('#amount-problem')).toBe('Enter an amount.');
      expect(page.text('#term-problem')).toBe('Enter a term.');
      for (const field of ['#customer', '#amount', '#term']) {
        expect(page.find(field).getAttribute('aria-invalid')).toBe('true');
      }
      expectNothingSent();
    });

    it('sends nothing while a value is over its limit', async () => {
      await page.fillIn();
      await page.type('#amount', '75000.01');
      await page.click(submit);

      expect(page.text('#amount-problem')).toBe('The amount may not exceed €75,000.00.');
      expectNothingSent();
    });

    it('checks the values again when another loan is picked', async () => {
      await page.type('#amount', '100000');
      await page.type('#term', '120');
      expect(page.texts('.field .error')).toEqual(['', '', '']);

      await page.choose('#kind', 'Car loan');
      expect(page.text('#amount-hint')).toBe('Up to €120,000.00');
      expect(page.text('#term-hint')).toBe('12 to 84');
      expect(page.text('#amount-problem')).toBe('');
      expect(page.text('#term-problem')).toBe('The term must be 12 to 84 months.');

      await page.choose('#kind', 'Personal loan');
      expect(page.text('#amount-problem')).toBe('The amount may not exceed €75,000.00.');
    });

    it('sends the application and waits for the answer', async () => {
      await page.fillIn();
      expect(page.find<HTMLButtonElement>(submit).disabled).toBeFalse();
      await page.click(submit);

      expect(page.text('.loading')).toBe('Asking for a quote');
      expect(page.find<HTMLButtonElement>(submit).disabled).toBeTrue();
      const { request } = backend.expectOne(quoteUrl);
      expect(request.body).toEqual({
        customerId: 'c1',
        amount: 12_000,
        termMonths: 18,
        currency: 'EUR',
      });
    });

    it('shows the offer', async () => {
      await page.fillIn();
      await page.click(submit);
      await answer(offer);

      expect(page.text('.tier')).toBe('Silver');
      expect(page.text('.payment')).toBe('€700.95');
      expect(page.text('.rate')).toBe('6.40%');
      expect(page.text('.loan')).toBe('€12,000.00 over 1 year 6 months');
      expect(page.text('.interest')).toBe('€617.17');
      expect(page.has('.review')).toBeFalse();
      expect(page.has('.problems')).toBeFalse();
      expect(page.has('.loading')).toBeFalse();
      expect(page.find<HTMLButtonElement>(submit).disabled).toBeFalse();
    });

    it('says that an employee reviews the application', async () => {
      await page.fillIn();
      await page.click(submit);
      await answer({ ...offer, manualReview: true });

      expect(page.text('.review')).toContain('An employee reviews this application');
    });

    it('shows the schedule per year, and per month on request', async () => {
      const years = [
        'Year 1 €8,411.40 €539.75 €7,871.65 €4,128.35',
        'Year 2 €4,205.77 €77.42 €4,128.35 €0.00',
      ];
      await page.fillIn();
      await page.click(submit);
      await answer(offer);
      expect(page.rows('tbody tr')).toEqual(years);
      expect(page.rows('tfoot tr')).toEqual(['Total €12,617.17 €617.17 €12,000.00']);
      expect(page.find('.toggle').getAttribute('aria-pressed')).toBe('false');
      expect(page.has('.subtotal')).toBeFalse();

      await page.click('.toggle');
      const rows = page.rows('tbody tr');
      expect(rows.length).toBe(20);
      expect(rows[0]).toBe('Month 1 €700.95 €64.00 €636.95 €11,363.05');
      expect(rows[12]).toBe(years[0]);
      expect(rows[18]).toBe('Month 18 €701.02 €3.72 €697.30 €0.00');
      expect(page.rows('.subtotal')).toEqual(years);
      expect(page.find('.toggle').getAttribute('aria-pressed')).toBe('true');

      await page.click('.toggle');
      expect(page.rows('tbody tr')).toEqual(years);
    });

    it('shows every problem the bank has', async () => {
      await page.fillIn();
      await page.click(submit);
      await answer(
        [
          { code: 'amount.max', message: 'The amount is too high.' },
          { code: 'term.range', message: 'The term is too long.' },
        ],
        422,
      );

      expect(page.texts('.problems li')).toEqual([
        'The amount is too high.',
        'The term is too long.',
      ]);
      expect(page.has('lending-offer-details')).toBeFalse();
    });

    it('drops the answer when the application changes', async () => {
      await page.fillIn();
      await page.click(submit);
      await answer(offer);
      expect(page.has('lending-offer-details')).toBeTrue();

      await page.type('#amount', '13000');
      expect(page.has('lending-offer-details')).toBeFalse();
    });

    it('cancels a pending request when the application changes', async () => {
      await page.fillIn();
      await page.click(submit);
      const pending = backend.expectOne(quoteUrl);

      await page.choose('#customer', 'Sam Sample (Premier)');
      expect(pending.cancelled).toBeTrue();
      expect(page.has('.loading')).toBeFalse();
    });

    it('asks again with the same values after a refusal', async () => {
      await page.fillIn();
      await page.click(submit);
      await answer([{ code: 'customer.notFound', message: 'customer was not found.' }], 404);
      expect(page.texts('.problems li')).toEqual(['customer was not found.']);

      await page.click(submit);
      await answer(offer);
      expect(page.has('.problems')).toBeFalse();
      expect(page.text('.payment')).toBe('€700.95');
    });
  });
});

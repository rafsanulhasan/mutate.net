import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { Account, NewTransfer } from '../../src/api';
import { PaymentsPage } from '../../src/PaymentsPage';

const customers = [{ id: 'alex', name: 'Alex Example' }, { id: 'sam', name: 'Sam Sample' }];
let accounts: Record<string, Account[]>;
let sent: NewTransfer[];
let rates: Record<string, number>;
let refuse: { status: number; body: unknown } | undefined;
let release: Promise<void> | undefined;

const account = (id: string, currency: string, amount: number, status = 'Open'): Account => ({ id, currency, balance: amount, available: amount, status });

// The whole page against a small bank behind fetch: components, hook, rules, quote and api together.
beforeEach(() => {
  accounts = {
    alex: [account('eur', 'EUR', 2500), account('usd', 'USD', 750), account('old', 'EUR', 10, 'Frozen'), account('yen', 'JPY', 9000)],
    sam: [],
  };
  sent = [];
  rates = { 'EUR/USD': 1.08, 'JPY/EUR': 0.0061 };
  refuse = undefined;
  release = undefined;
  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status });
    if (url === '/api/customers') return json(customers);
    if (url.startsWith('/api/rates/')) {
      const rate = rates[url.slice('/api/rates/'.length)];
      return rate ? json(rate) : new Response('', { status: 404 });
    }
    if (url === '/api/transfers') {
      await release;
      if (refuse) return json(refuse.body, refuse.status);
      const transfer = JSON.parse(init!.body as string) as NewTransfer;
      sent.push(transfer);
      accounts['alex'] = accounts['alex']!.map((a) => (a.id === 'eur' ? account('eur', 'EUR', 2397.5) : a));
      return json({ id: 'r1', debited: 102.5, credited: 108, fee: 2.5, rate: 1.08 });
    }
    return json(accounts[url.split('/')[3]!]);
  });
});

const user = userEvent.setup();
const field = (name: string | RegExp) => screen.findByLabelText(name);
const send = () => user.click(screen.getByRole('button', { name: 'Send' }));

async function fill({ from = 'eur', to = 'usd', amount = '100', reference = 'Holiday' }) {
  await user.selectOptions(await field('From'), from);
  await user.selectOptions(await field('To'), to);
  if (amount) await user.type(await field(/^Amount/), amount);
  if (reference) await user.type(await field('Reference'), reference);
}

describe('payments page', () => {
  it('shows the accounts of the first customer', async () => {
    render(<PaymentsPage />);
    const rows = within(await screen.findByRole('table')).getAllByRole('row').map((r) => r.textContent);
    expect(rows).toEqual(['AccountBalanceStatus', 'EUR€2,500.00Open', 'USD$750.00Open', 'EUR€10.00Frozen', 'JPY¥9,000Open']);
    const from = await field('From');
    expect(from).toHaveProperty('value', 'eur');
    expect(within(from).getAllByRole<HTMLOptionElement>('option').map((o) => [o.textContent, o.disabled])).toEqual([
      ['Pick an account', false],
      ['EUR account, €2,500.00 available', false],
      ['USD account, $750.00 available', false],
      ['EUR account, €10.00 available (frozen)', true],
      ['JPY account, ¥9,000 available', false],
    ]);
    expect(await field('Amount in EUR')).toBeTruthy();
  });

  it('sends a transfer to another currency and shows the new balance', async () => {
    render(<PaymentsPage />);
    await fill({});
    await user.click(await field(/Instant/));
    expect(await screen.findByText('Fee €2.50, €102.50 in total. $108.00 arrives at a rate of 1.08.')).toBeTruthy();
    await send();
    expect((await screen.findByRole('status')).textContent).toBe(
      'Sent. €102.50 left your EUR account, €2.50 of it as a fee, and $108.00 arrived.',
    );
    expect(sent).toEqual([{ from: 'eur', to: 'usd', amount: 100, reference: 'Holiday', instant: true }]);
    expect(await screen.findByText('€2,397.50')).toBeTruthy();
    expect(await field('Reference')).toHaveProperty('value', '');
    expect(await field(/^Amount/)).toHaveProperty('value', '');
  });

  it('points out every mistake and sends nothing', async () => {
    render(<PaymentsPage />);
    await fill({ to: '', amount: '', reference: '' });
    await send();
    for (const text of ['Pick an account to pay to.', 'Enter an amount, such as 12.50.', 'Say what the transfer is for.']) {
      expect(screen.getByText(text)).toBeTruthy();
    }
    expect(sent).toEqual([]);
  });

  it('counts the fee when it checks what is available, and takes the correction', async () => {
    render(<PaymentsPage />);
    await fill({ amount: '2495' });
    await screen.findByText(/in total/);
    await send();
    expect(screen.getByText('Only €2,500.00 is available.')).toBeTruthy();
    await user.clear(await field(/^Amount/));
    await user.type(await field(/^Amount/), '100');
    await send();
    expect(await screen.findByRole('status')).toBeTruthy();
    expect(screen.queryByText('Only €2,500.00 is available.')).toBeNull();
  });

  it('works out yen in whole yen', async () => {
    render(<PaymentsPage />);
    await fill({ from: 'yen', to: 'eur', amount: '1000' });
    expect(await screen.findByText('Fee ¥2, ¥1,002 in total. €6.10 arrives at a rate of 0.0061.')).toBeTruthy();
  });

  it('cannot send without a rate', async () => {
    render(<PaymentsPage />);
    await fill({ to: 'yen' });
    expect(await screen.findByText('There is no rate for these currencies now.')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Send' })).toHaveProperty('disabled', true);
    expect(screen.queryByText(/in total/)).toBeNull();
  });

  it('shows why the bank refused, keeps the form, and can try again', async () => {
    refuse = { status: 422, body: [{ code: 'transfer.review', message: 'Large transfers need a review.' }] };
    render(<PaymentsPage />);
    await fill({});
    await screen.findByText(/in total/);
    await send();
    expect((await screen.findByRole('alert')).textContent).toBe('Large transfers need a review.');
    expect(await field('Reference')).toHaveProperty('value', 'Holiday');
    refuse = undefined;
    await send();
    expect(await screen.findByRole('status')).toBeTruthy();
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('cannot send twice while the bank is busy', async () => {
    let done = () => {};
    release = new Promise((resolve) => (done = resolve));
    render(<PaymentsPage />);
    await fill({});
    await screen.findByText(/in total/);
    await send();
    expect(await screen.findByRole('button', { name: 'Sending…' })).toHaveProperty('disabled', true);
    done();
    expect(await screen.findByRole('button', { name: 'Send' })).toHaveProperty('disabled', false);
    expect(sent).toHaveLength(1);
  });

  it('starts over for another customer', async () => {
    render(<PaymentsPage />);
    await fill({});
    await screen.findByText(/in total/);
    await send();
    await screen.findByRole('status');
    await user.selectOptions(await field('Customer'), 'sam');
    expect(await screen.findByText('This customer has no accounts.')).toBeTruthy();
    expect(screen.queryByRole('status')).toBeNull();
    expect(screen.queryByRole('table')).toBeNull();
    await user.type(await field('Amount'), '5');
    await send();
    expect(sent).toHaveLength(1);
  });

  it('says so when the bank cannot be reached', async () => {
    vi.stubGlobal('fetch', async () => new Response('', { status: 503 }));
    render(<PaymentsPage />);
    expect((await screen.findByRole('alert')).textContent).toBe('The bank did not answer (503).');
    await waitFor(() => expect(screen.queryByLabelText('Customer')).toBeNull());
  });
});

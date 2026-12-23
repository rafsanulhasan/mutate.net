import { describe, expect, it, vi } from 'vitest';
import { getAccounts, getCustomers, getRate, RefusedError, sendTransfer } from '../../src/api';

function answer(body: unknown, status = 200) {
  const fetch = vi.fn(async () => new Response(typeof body === 'string' ? body : JSON.stringify(body), { status }));
  vi.stubGlobal('fetch', fetch);
  return fetch;
}

describe('bank api', () => {
  it('asks for customers, accounts and rates', async () => {
    const fetch = answer([{ id: '1' }]);
    expect(await getCustomers()).toEqual([{ id: '1' }]);
    await getAccounts('1');
    await getRate('EUR', 'USD');
    expect(fetch.mock.calls).toEqual([
      ['/api/customers', undefined],
      ['/api/customers/1/accounts', undefined],
      ['/api/rates/EUR/USD', undefined],
    ]);
  });

  it('posts a transfer as JSON', async () => {
    const fetch = answer({ id: 'r' });
    const transfer = { from: 'a', to: 'b', amount: 1.5, reference: 'x', instant: true };
    expect(await sendTransfer(transfer)).toEqual({ id: 'r' });
    expect(fetch).toHaveBeenCalledWith('/api/transfers', {
      method: 'POST',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify(transfer),
    });
  });

  it('passes on why the bank refused', async () => {
    const problems = [{ code: 'a', message: 'One.' }, { code: 'b', message: 'Two.' }];
    answer(problems, 422);
    const error = await getCustomers().catch((e: unknown) => e);
    expect(error).toBeInstanceOf(RefusedError);
    expect(error).toMatchObject({ message: 'One. Two.', problems });
  });

  it.each(['<html>', '{}'])('says so when the bank fails with %s', async (body) => {
    answer(body, 502);
    await expect(getCustomers()).rejects.toThrow('The bank did not answer (502).');
  });
});

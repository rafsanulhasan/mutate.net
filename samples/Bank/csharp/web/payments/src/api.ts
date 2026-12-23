export interface Customer {
  id: string;
  name: string;
}

export interface Account {
  id: string;
  currency: string;
  balance: number;
  available: number;
  status: string;
}

export interface NewTransfer {
  from: string;
  to: string;
  amount: number;
  reference: string;
  instant: boolean;
}

export interface Receipt {
  id: string;
  debited: number;
  credited: number;
  fee: number;
  rate: number;
}

export interface Problem {
  code: string;
  message: string;
}

/** What the bank refused, in words for the customer. */
export class RefusedError extends Error {
  constructor(readonly problems: readonly Problem[]) {
    super(problems.map((p) => p.message).join(' '));
  }
}

export function getCustomers(): Promise<Customer[]> {
  return request('/api/customers');
}

export function getAccounts(customerId: string): Promise<Account[]> {
  return request(`/api/customers/${customerId}/accounts`);
}

export function getRate(from: string, to: string): Promise<number> {
  return request(`/api/rates/${from}/${to}`);
}

export function sendTransfer(transfer: NewTransfer): Promise<Receipt> {
  return request('/api/transfers', {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify(transfer),
  });
}

async function request<T>(url: string, init?: RequestInit): Promise<T> {
  const response = await fetch(url, init);
  if (response.ok) {
    return (await response.json()) as T;
  }

  const body: unknown = await response.json().catch(() => undefined);
  if (Array.isArray(body)) {
    throw new RefusedError(body as Problem[]);
  }

  throw new Error(`The bank did not answer (${response.status}).`);
}

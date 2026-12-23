import { useState } from 'react';
import { type Account, getAccounts, getCustomers, type Receipt } from './api';
import { formatMoney, toMinor } from './money';
import { TransferForm } from './TransferForm';
import { useLoaded } from './useLoaded';

interface Sent {
  receipt: Receipt;
  from: Account;
  to: Account;
}

export function PaymentsPage() {
  const customers = useLoaded('all', getCustomers);
  const [picked, setPicked] = useState<string>();
  const [sent, setSent] = useState<Sent>();
  const customerId = picked ?? customers.value?.[0]?.id;
  const accounts = useLoaded(customerId, getAccounts);
  const error = customers.error ?? accounts.error;

  return (
    <main>
      <h1>Payments</h1>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {customers.value && (
        <label>
          Customer
          <select
            value={customerId}
            onChange={(e) => {
              setPicked(e.target.value);
              setSent(undefined);
            }}
          >
            {customers.value.map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
        </label>
      )}
      {accounts.value && (
        <>
          <Balances accounts={accounts.value} />
          <h2>New transfer</h2>
          <TransferForm
            key={customerId}
            accounts={accounts.value}
            onSent={(receipt, from, to) => {
              setSent({ receipt, from, to });
              accounts.reload();
            }}
          />
        </>
      )}
      {sent && <ReceiptNote {...sent} />}
    </main>
  );
}

function Balances({ accounts }: { accounts: readonly Account[] }) {
  if (accounts.length === 0) {
    return <p>This customer has no accounts.</p>;
  }

  return (
    <table>
      <thead>
        <tr>
          <th>Account</th>
          <th>Balance</th>
          <th>Status</th>
        </tr>
      </thead>
      <tbody>
        {accounts.map((a) => (
          <tr key={a.id}>
            <td>{a.currency}</td>
            <td className="amount">{formatMoney(toMinor(a.balance, a.currency), a.currency)}</td>
            <td>{a.status}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function ReceiptNote({ receipt, from, to }: Sent) {
  const money = (amount: number, currency: string) => formatMoney(toMinor(amount, currency), currency);
  return (
    <section className="receipt" role="status">
      <p>
        {`Sent. ${money(receipt.debited, from.currency)} left your ${from.currency} account, `}
        {`${money(receipt.fee, from.currency)} of it as a fee, and ${money(receipt.credited, to.currency)} arrived.`}
      </p>
    </section>
  );
}

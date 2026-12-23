import { type FormEvent, useState } from 'react';
import { AccountSelect } from './AccountSelect';
import { type Account, getRate, type Receipt, sendTransfer } from './api';
import { formatMoney, parseAmount, toAmount } from './money';
import { quoteTransfer } from './quote';
import { checkTransfer, type Draft, type Mistakes } from './transfer-rules';
import { useLoaded } from './useLoaded';

interface Props {
  accounts: readonly Account[];
  onSent: (receipt: Receipt, from: Account, to: Account) => void;
}

const loadRate = (pair: string) => {
  const [from = '', to = ''] = pair.split('/');
  return getRate(from, to);
};

export function TransferForm({ accounts, onSent }: Props) {
  const [fromId, setFromId] = useState(accounts.find((a) => a.status === 'Open')?.id ?? '');
  const [toId, setToId] = useState('');
  const [amount, setAmount] = useState('');
  const [reference, setReference] = useState('');
  const [instant, setInstant] = useState(false);
  const [mistakes, setMistakes] = useState<Mistakes>({});
  const [refusal, setRefusal] = useState('');
  const [sending, setSending] = useState(false);

  const from = accounts.find((a) => a.id === fromId);
  const to = accounts.find((a) => a.id === toId);
  const foreign = from !== undefined && to !== undefined && from.currency !== to.currency;
  const loaded = useLoaded(foreign ? `${from.currency}/${to.currency}` : undefined, loadRate);
  const rate = foreign ? loaded.value : 1;

  const minor = from && parseAmount(amount, from.currency);
  const quote =
    from && to && minor !== undefined && rate !== undefined
      ? quoteTransfer(minor, from.currency, to.currency, rate, instant)
      : undefined;

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (from === undefined) {
      return;
    }

    const draft: Draft = { from, to, amount, reference, instant };
    const found = checkTransfer(draft, quote);
    setMistakes(found);
    setRefusal('');
    if (Object.keys(found).length > 0 || to === undefined || minor === undefined) {
      return;
    }

    setSending(true);
    try {
      const receipt = await sendTransfer({
        from: from.id,
        to: to.id,
        amount: toAmount(minor, from.currency),
        reference: reference.trim(),
        instant,
      });
      setAmount('');
      setReference('');
      onSent(receipt, from, to);
    } catch (error) {
      setRefusal((error as Error).message);
    } finally {
      setSending(false);
    }
  }

  return (
    <form onSubmit={submit} noValidate>
      <AccountSelect label="From" accounts={accounts} value={fromId} onChange={setFromId} />
      <AccountSelect label="To" accounts={accounts} value={toId} error={mistakes.to} onChange={setToId} />
      <div className="field">
        <label>
          Amount{from && ` in ${from.currency}`}
          <input inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </label>
        {mistakes.amount && <p className="error">{mistakes.amount}</p>}
      </div>
      <div className="field">
        <label>
          Reference
          <input value={reference} onChange={(e) => setReference(e.target.value)} />
        </label>
        {mistakes.reference && <p className="error">{mistakes.reference}</p>}
      </div>
      <div className="actions">
        <label className="checkbox">
          <input type="checkbox" checked={instant} onChange={(e) => setInstant(e.target.checked)} />
          Instant (0.50 extra)
        </label>
        {from && to && quote && quote.credit > 0 && (
          <p className="hint">
            {`Fee ${formatMoney(quote.fee, from.currency)}, ${formatMoney(quote.debit, from.currency)} in total. `}
            {foreign && `${formatMoney(quote.credit, to.currency)} arrives at a rate of ${rate}.`}
          </p>
        )}
        {foreign && loaded.error && <p className="error">There is no rate for these currencies now.</p>}
        <button type="submit" disabled={sending || (foreign && rate === undefined)}>
          {sending ? 'Sending…' : 'Send'}
        </button>
        {refusal && (
          <p className="error" role="alert">
            {refusal}
          </p>
        )}
      </div>
    </form>
  );
}

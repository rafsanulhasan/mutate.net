import type { Account } from './api';
import { formatMoney, toMinor } from './money';

interface Props {
  label: string;
  accounts: readonly Account[];
  value: string;
  error?: string | undefined;
  onChange: (id: string) => void;
}

/** Open accounts can be picked; the others are shown but cannot. */
export function AccountSelect({ label, accounts, value, error, onChange }: Props) {
  return (
    <div className="field">
      <label>
        {label}
        <select value={value} onChange={(e) => onChange(e.target.value)}>
          <option value="">Pick an account</option>
          {accounts.map((a) => (
            <option key={a.id} value={a.id} disabled={a.status !== 'Open'}>
              {`${a.currency} account, ${formatMoney(toMinor(a.available, a.currency), a.currency)} available`}
              {a.status !== 'Open' && ` (${a.status.toLowerCase()})`}
            </option>
          ))}
        </select>
      </label>
      {error && <p className="error">{error}</p>}
    </div>
  );
}

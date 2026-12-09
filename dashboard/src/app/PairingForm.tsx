import { useState, type FormEvent } from 'react';
import { KeyRound } from 'lucide-react';
import { Card } from '../ui/Card';
import { pairWithToken } from '../telemetry/connection';
import { formatToken, isValidToken, normalizeToken } from '../telemetry/pairing';

/**
 * Pairing by the 8-character code the agent prints ("ABCD-2345"). Typing is forgiving:
 * lower case, spaces and the dash are all fine; the dash is inserted automatically.
 */
export function PairingForm({ rejected, reason }: { rejected: boolean; reason?: string | null }) {
  const [value, setValue] = useState('');
  const [error, setError] = useState<string | null>(null);
  const complete = normalizeToken(value).length === 8;

  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (!isValidToken(value)) {
      setError('The code has 8 characters: digits 2–9 and letters A–Z without I, L and O.');
      return;
    }
    setError(null);
    pairWithToken(value);
    setValue('');
  };

  return (
    <Card>
      <div className="mb-3 flex items-center gap-2">
        <KeyRound className="size-4 text-muted" strokeWidth={1.5} />
        <h2 className="label">Pair this display</h2>
      </div>
      <p className="mb-4 text-[13px] leading-relaxed text-muted">
        {rejected
          ? (reason ?? 'The agent rejected the code. It may have been regenerated on the PC.')
          : 'Enter the pairing code shown by the DexPanel Agent on your PC, or open its pairing link.'}
      </p>
      <form onSubmit={submit} className="flex flex-col gap-3">
        <input
          value={value}
          onChange={(e) => {
            setValue(formatToken(e.target.value));
            setError(null);
          }}
          placeholder="ABCD-2345"
          aria-label="Pairing code"
          inputMode="text"
          autoCapitalize="characters"
          autoCorrect="off"
          autoComplete="one-time-code"
          spellCheck={false}
          maxLength={9}
          className="h-14 rounded-[10px] border border-border bg-bg px-3 text-center font-mono text-[24px] tracking-[0.18em] text-text outline-none placeholder:text-faint focus:border-muted"
        />
        {error && <p className="text-[12px] text-crit">{error}</p>}
        <button
          type="submit"
          className="h-11 rounded-[10px] bg-text text-[14px] font-medium text-bg active:opacity-80 disabled:opacity-30"
          disabled={!complete}
        >
          Pair
        </button>
      </form>
    </Card>
  );
}
